using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;
using Serilog;

namespace MainAPP.Services;

/// <summary>
/// 主动异常监测阈值。全部为建议初始值，可按设备 / 产品（机型）/ 班次覆盖，
/// 并随 <see cref="AnomalyMonitoringSettings"/> 持久化到 monitoring_settings.json。
/// </summary>
public sealed class AnomalyThresholds
{
    // 产量异常：历史同期基线，下降 20%
    public double ProductionDropPercent { get; set; } = 20.0;
    public int ProductionWindowMinutes { get; set; } = 30;

    // 节拍异常：滚动中位数，增加 15%
    public double CycleTimeIncreasePercent { get; set; } = 15.0;

    // OEE 异常：同班次对比，下降 10 个百分点
    public double OeeDropPoints { get; set; } = 10.0;

    // 报警频率异常：10 分钟内重复 5 次
    public int AlarmRepeatCount { get; set; } = 5;
    public int AlarmWindowMinutes { get; set; } = 10;

    // 长时间停机：超过 10 分钟
    public int LongDowntimeMinutes { get; set; } = 10;

    // 微停机频繁：短停机聚合超过历史基线 2 倍
    public double MicroStopMultiplier { get; set; } = 2.0;
    public int MicroStopMaxSeconds { get; set; } = 120;
    public int MicroStopMinCount { get; set; } = 3;
    public int MicroStopWindowMinutes { get; set; } = 30;

    // 良率下降：下降 3 个百分点，且满足最小样本量
    public double YieldDropPoints { get; set; } = 3.0;
    public int YieldMinSamples { get; set; } = 30;

    // 工单进度异常：实际落后计划 15%
    public double WorkOrderBehindPercent { get; set; } = 15.0;

    // 通信异常：离线持续超过 60 秒
    public int CommunicationLossSeconds { get; set; } = 60;

    // 数据冻结：超过预期更新周期（默认 60 秒）
    public int DataFrozenSeconds { get; set; } = 60;

    // 基线样本要求：最近 7 天，至少 3 个有效历史样本
    public int BaselineLookbackDays { get; set; } = 7;
    public int BaselineMinSamples { get; set; } = 3;

    // 去重与忽略
    public int DedupeWindowMinutes { get; set; } = 30;
    public int IgnoreMinutes { get; set; } = 60;

    // 后台检测周期（秒），需保证异常成立后 60 秒内生成提醒
    public int DetectionIntervalSeconds { get; set; } = 15;

    public AnomalyThresholds Clone() => (AnomalyThresholds)MemberwiseClone();
}

/// <summary>每日固定时段（支持跨天，如 22:00-06:00）。</summary>
public sealed class MonitoringTimeRange
{
    public TimeSpan Start { get; set; }
    public TimeSpan End { get; set; }

    public bool Contains(TimeSpan timeOfDay)
    {
        if (Start == End) return false;
        if (End > Start)
            return timeOfDay >= Start && timeOfDay < End;
        return timeOfDay >= Start || timeOfDay < End;
    }
}

/// <summary>一次性的计划停机区间（按绝对时间）。</summary>
public sealed class PlannedDowntimePeriod
{
    public DateTime From { get; set; }
    public DateTime To { get; set; }

    public bool Contains(DateTime time) => time >= From && time < To;
}

/// <summary>
/// 排除规则：换型、计划停机、休息时间。命中的时间点不参与异常判定，
/// 历史基线窗口也沿用同一套时段配置。
/// </summary>
public sealed class AnomalyExclusionSettings
{
    public bool ExcludeChangeover { get; set; } = true;

    /// <summary>换型保护时长（分钟）：工单启动后的保护窗口内不触发异常。</summary>
    public int ChangeoverMinutes { get; set; } = 15;

    public bool ExcludePlannedDowntime { get; set; } = true;

    /// <summary>每日计划停机时段（如设备例行保养）。</summary>
    public List<MonitoringTimeRange> PlannedDowntimeWindows { get; set; } = [];

    /// <summary>一次性计划停机区间。</summary>
    public List<PlannedDowntimePeriod> PlannedDowntimePeriods { get; set; } = [];

    public bool ExcludeBreaks { get; set; } = true;

    /// <summary>每日休息时间（如午餐、交接班）。</summary>
    public List<MonitoringTimeRange> BreakWindows { get; set; } = [];

    public bool IsExcludedAt(DateTime now, bool inChangeover)
    {
        if (ExcludeChangeover && inChangeover)
            return true;
        if (ExcludePlannedDowntime)
        {
            if (PlannedDowntimePeriods.Any(period => period.Contains(now)))
                return true;
            var timeOfDay = now.TimeOfDay;
            if (PlannedDowntimeWindows.Any(window => window.Contains(timeOfDay)))
                return true;
        }
        if (ExcludeBreaks)
        {
            var timeOfDay = now.TimeOfDay;
            if (BreakWindows.Any(window => window.Contains(timeOfDay)))
                return true;
        }
        return false;
    }
}

/// <summary>
/// 主动监测配置：全局阈值 + 排除规则 + 按设备/产品/班次的阈值覆盖 + 禁用规则。
/// 持久化到 Config/monitoring_settings.json。
/// </summary>
public sealed class AnomalyMonitoringSettings
{
    public const string SettingsFileName = "monitoring_settings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public AnomalyThresholds Thresholds { get; set; } = new();

    public AnomalyExclusionSettings Exclusions { get; set; } = new();

    public HashSet<AnomalyRuleKind> DisabledRules { get; set; } = [];

    /// <summary>按设备 Id 覆盖阈值。</summary>
    public Dictionary<string, AnomalyThresholds> DeviceOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>按产品/机型（Device.MachineType）覆盖阈值。</summary>
    public Dictionary<string, AnomalyThresholds> ProductOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>按班次名称覆盖阈值。</summary>
    public Dictionary<string, AnomalyThresholds> ShiftOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsRuleEnabled(AnomalyRuleKind rule) => !DisabledRules.Contains(rule);

    /// <summary>解析设备实际生效阈值：基础 → 产品 → 班次 → 设备（越具体优先级越高）。</summary>
    public AnomalyThresholds ResolveThresholds(Device device, string? shiftName)
    {
        var resolved = Thresholds.Clone();
        if (TryGetOverride(ProductOverrides, device.MachineType, out var product))
            resolved = product.Clone();
        if (TryGetOverride(ShiftOverrides, shiftName, out var shift))
            resolved = shift.Clone();
        if (TryGetOverride(DeviceOverrides, device.Id, out var deviceOverride))
            resolved = deviceOverride.Clone();
        return resolved;
    }

    private static bool TryGetOverride(Dictionary<string, AnomalyThresholds> map, string? key, out AnomalyThresholds value)
    {
        value = null!;
        if (map.Count == 0 || string.IsNullOrWhiteSpace(key))
            return false;
        foreach (var pair in map)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = pair.Value;
                return true;
            }
        }
        return false;
    }

    public static AnomalyMonitoringSettings Load(AppSettings settings)
    {
        try
        {
            var path = settings.GetFilePath(SettingsFileName);
            if (!File.Exists(path))
                return new AnomalyMonitoringSettings();
            var json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<AnomalyMonitoringSettings>(json, JsonOptions);
            return loaded ?? new AnomalyMonitoringSettings();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "加载主动异常监测配置失败，使用默认阈值");
            return new AnomalyMonitoringSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            var path = settings.GetFilePath(SettingsFileName);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "保存主动异常监测配置失败");
        }
    }

    public static string RuleTitle(AnomalyRuleKind rule) => AssistantMonitoringVocabulary.RuleName(rule);
}
