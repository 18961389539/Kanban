using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Metrics;
using LicenseManager.Models;
using LicenseManager.Services;
using MainAPP.Models;
using OfflineCause = Kanban.Contracts.Enums.OfflineCause;
using MainAPP.ViewModels;
using Microsoft.Extensions.Logging;

namespace MainAPP.Services;

/// <summary>按领域拆分：Devices。</summary>
public sealed partial class AssistantFactSheet
{
    private string RuntimeSection(
        DateTime now,
        IReadOnlyList<Device> devices,
        AssistantEvidenceStore? evidence = null)
    {
        var runtimes = _devices.GetRuntimesSnapshot();
        var wanted = devices.Select(device => device.Id).ToHashSet(StringComparer.Ordinal);
        var rows = runtimes.Where(runtime => wanted.Contains(runtime.DeviceId)).ToList();
        if (evidence != null)
        {
            var source = MainAPP.Resources.AssistantEvidenceText.SourceRuntime;
            var collected = DateTime.Now;
            var (shift, start, end) = ShiftConfigResolver.ResolveCurrentShift(_settings.GetShiftsSnapshot(), now);
            var from = start == default ? now.Date : start;
            var to = end == default ? now : end;
            foreach (var row in rows)
            {
                var device = devices.FirstOrDefault(item => item.Id == row.DeviceId);
                var name = device?.Name ?? row.DeviceId;
                var resolved = evidence.ResolveDevice(name) ?? row.DeviceId;
                void Add(string metric, decimal value, string unit)
                    => evidence.Add(new AssistantEvidence("", resolved, metric, value, unit, from, to, source, collected));
                Add(AssistantMetric.OkCount, row.TotalOkProduction, AssistantUnit.Piece);
                Add(AssistantMetric.NgCount, row.TotalNgProduction, AssistantUnit.Piece);
                Add(AssistantMetric.Oee, Round1(row.Oee * 100), AssistantUnit.Percent);
                Add(AssistantMetric.PerformanceRate, Round1(row.PerformanceRate * 100), AssistantUnit.Percent);
                Add(AssistantMetric.AvailabilityRate, Round1(row.AvailabilityRate * 100), AssistantUnit.Percent);
                Add(AssistantMetric.QualityRate,
                    Round1(OeeCalculator.CalculateQualityRate(row.TotalOkProduction, row.TotalNgProduction) * 100),
                    AssistantUnit.Percent);
            }
        }

        return string.Join("\n", ShiftLines(now, devices, rows.ToDictionary(runtime => runtime.DeviceId), _settings.GetShiftsSnapshot()));
    }

    private string AccountSection()
    {
        var accounts = _users == null ? [] : _users.GetAll().ToList();
        return string.Join("\n", AccountLines(accounts));
    }

    private string AuditSection(DateTime from, DateTime to, string period)
    {
        if (_audit == null)
            return $"{period}没有审计记录。";
        var (items, total) = _audit.QueryPaged(from, to, null, null, null, null, 1, MaxListedRows);
        var lines = AuditLines(items, period).ToList();
        if (total > items.Count)
            lines.Add("还有更多审计记录，这次没有全部列出。");
        return string.Join("\n", lines);
    }

    private static IEnumerable<string> AddressLines(IReadOnlyList<Device> devices)
    {
        foreach (var device in devices.OrderBy(device => device.Name, StringComparer.Ordinal))
        {
            var parts = new List<string>();
            Add(device.OkCountAddress, "合格计数");
            Add(device.NgCountAddress, "不良计数");
            Add(device.StatusCountAddress, "状态");
            Add(device.RecipeAddress, "配方");
            foreach (var alarm in device.Alarms)
                Add(alarm.PlcAddress, string.IsNullOrWhiteSpace(alarm.Name) ? "报警" : alarm.Name.Trim());
            if (parts.Count == 0 || string.IsNullOrWhiteSpace(device.Name))
                continue;
            yield return $"{device.Name.Trim()} 的地址：{string.Join("、", parts)}。";

            void Add(string? address, string label)
            {
                if (!string.IsNullOrWhiteSpace(address))
                    parts.Add($"{label} {address.Trim()}");
            }
        }
    }

    private string ConfigSection()
    {
        var settings = _settings;
        var shifts = settings.GetShiftsSnapshot();
        var shiftText = shifts.Count == 0
            ? "未配置"
            : string.Join("；", shifts.Select(shift => $"{Blank(shift.Name)} {Clock(shift.StartTime)} 至 {Clock(shift.EndTime)}"));
        var lines = new List<string>
        {
            $"采集：轮询间隔 {settings.PollingIntervalMs} 毫秒，历史写入每 {settings.HistoryWriteIntervalScans} 次扫描，批量读上限 {settings.PlcBatchReadMaxLength} 个值、可跨 {settings.PlcBatchReadMaxGapSlots} 个空洞，PLC 品牌 {BrandText(settings.PlcConfig.Brand)}，超时 {settings.PlcConfig.TimeoutMs} 毫秒。",
            $"运行：{RunModeText(settings.RunMode)}，{DataModeText(settings.DataMode)}，看板刷新间隔 {settings.DashboardRefreshIntervalMs} 毫秒，采集服务地址 {Blank(settings.CollectorHubUrl)}。",
            $"显示：语言 {Blank(settings.EffectiveLanguageCode)}，标题 {Blank(settings.AppTitle)}，{(settings.IsDarkTheme ? "暗色主题" : "浅色主题")}，界面缩放 {settings.UiScale * 100:0}%，轮播{(settings.IsDisplayCarouselActive ? "开启" : "关闭")}，报警声音{(settings.EnableAlarmSound ? "开启" : "关闭")}。",
            $"日报：自动日报{(settings.EnableAutomaticDailyReport ? "开启" : "关闭")}，生成时刻 {Clock(settings.AutomaticDailyReportTime)}，{(settings.AutomaticDailyReportIsMaster ? "主节点" : "非主节点")}。",
            $"班次：{shiftText}。",
            $"阈值：综合 OEE {Percent(KpiThresholds.OeeGood)} 绿、{Percent(KpiThresholds.OeeWarning)} 黄；达成率 {Percent(KpiThresholds.AchievementGood)} 绿、{Percent(KpiThresholds.AchievementWarning)} 黄；良品率 {Percent(KpiThresholds.QualityGood)} 绿、{Percent(KpiThresholds.QualityWarning)} 黄；不良率 {Percent(KpiThresholds.NgRateWarning)} 警告、{Percent(KpiThresholds.NgRateDanger)} 严重。",
            $"授权：{LicenseText()}。",
            $"AI 模型：{AiModelText()}",
        };
        return string.Join("\n", lines);
    }

    private string LicenseText()
        => _license == null
            ? "未获取"
            : LicenseStatusText(_license.CurrentStatus, _license.CurrentLicense, _license.MachineCode, _license.RemainingTrialDays);

    internal static string LicenseStatusText(LicenseStatus status, LicenseInfo? license, string? machineCode, int? remainingTrialDays)
    {
        var state = status switch
        {
            LicenseStatus.Active when license?.IsPermanent == true => "已激活，永久授权",
            LicenseStatus.Active => $"已激活，到期 {license?.ExpireDate?.ToLocalTime():yyyy-MM-dd}",
            LicenseStatus.Trial => $"试用中，剩余 {remainingTrialDays ?? 0} 天",
            LicenseStatus.TrialExpired => "试用已过期，未激活",
            LicenseStatus.TrialManipulated => "试用失效（检测到时间回拨），未激活",
            LicenseStatus.Expired => $"已激活但已过期（到期 {license?.ExpireDate?.ToLocalTime():yyyy-MM-dd}）",
            LicenseStatus.MachineMismatch => "激活码与本机机器码不匹配",
            _ => "未激活",
        };
        var machine = string.IsNullOrWhiteSpace(machineCode) ? "未知" : machineCode.Trim();
        return $"{state}，机器码 {machine}";
    }

    private string AiModelText()
    {
        var model = _settings.AiModel;
        if (model == null || !model.Enabled)
            return "远程模型未开启，使用内置本地模型。";
        var key = string.IsNullOrWhiteSpace(model.ApiKey) ? "未配置" : "已配置";
        return $"远程模型已开启，地址 {Blank(model.EndpointUrl)}，模型 {Blank(model.ModelName)}，思考强度 {EffortText(model.EffectiveReasoningEffort)}，密钥{key}。";
    }

    private static string EffortText(string effort) => effort switch
    {
        "none" => "关闭",
        "low" => "低",
        "medium" => "中",
        "high" => "高",
        _ => "最大",
    };

    private string DeviceConfigSection(IReadOnlyList<Device> devices)
    {
        var lines = new List<string>();
        foreach (var device in devices.OrderBy(device => device.Name, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(device.Name))
                continue;
            var profile = _settings.FindConnectionProfile(device.ConnectionProfileId);
            var profileName = profile == null ? Blank(device.ConnectionProfileId) : Blank(profile.Name);
            var parts = new List<string> { $"机型 {Blank(device.MachineType)}", $"连接档案 {profileName}" };
            parts.Add(device.TargetCycle > 0 ? $"目标产能 {device.TargetCycle} 件/小时" : "目标产能 未设");
            if (!string.IsNullOrWhiteSpace(device.ProductionResetAddress))
                parts.Add($"复位地址 {device.ProductionResetAddress.Trim()}");
            if (!string.IsNullOrWhiteSpace(device.RecipeAddress))
                parts.Add($"配方地址 {device.RecipeAddress.Trim()}");
            parts.Add($"报警 {device.Alarms.Count} 个、缺陷 {device.Defects.Count} 个、计数报警 {device.CounterAlarms.Count} 个、数据源 {device.Sources.Count} 个");
            lines.Add($"{device.Name.Trim()}：{string.Join("，", parts)}。");
        }
        if (lines.Count == 0)
            lines.Add("没有设备配置。");

        foreach (var profile in _settings.CreateConnectionProfilesSnapshot())
        {
            var config = profile.Config;
            if (config == null)
                continue;
            lines.Add($"PLC 连接 {Blank(profile.Name)}：{BrandText(config.Brand)}，{Blank(config.IpAddress)}:{config.Port}，超时 {config.TimeoutMs} 毫秒。");
        }
        return string.Join("\n", lines);
    }

    private string RecipeSection(IReadOnlyList<Device> devices, bool oneDevice)
    {
        if (_recipes == null)
            return "配方库这次没有查到。";
        var all = _recipes.Recipes.ToList();
        if (all.Count == 0)
            return "配方库是空的。";
        var recipes = all;
        if (oneDevice && devices.Count > 0)
        {
            var types = devices
                .Select(device => device.MachineType?.Trim() ?? "")
                .Where(type => type.Length > 0)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            recipes = recipes
                .Where(recipe => string.IsNullOrWhiteSpace(recipe.MachineType) || types.Contains(recipe.MachineType.Trim()))
                .ToList();
            if (recipes.Count == 0)
                return "没有适合这台设备机型的配方。";
        }

        var lines = new List<string> { $"配方库共 {recipes.Count} 个。" };
        foreach (var recipe in recipes.OrderBy(recipe => recipe.Name, StringComparer.Ordinal))
        {
            var machine = string.IsNullOrWhiteSpace(recipe.MachineType) ? "通用" : recipe.MachineType.Trim();
            var items = recipe.Items.ToList();
            var itemText = items.Count == 0
                ? "没有参数"
                : string.Join("、", items.Select(item =>
                {
                    var unit = string.IsNullOrWhiteSpace(item.Unit) ? "" : $" {item.Unit.Trim()}";
                    var range = item.Min.HasValue || item.Max.HasValue
                        ? $"，范围 {BoundText(item.Min)}~{BoundText(item.Max)}"
                        : "";
                    return $"{Blank(item.ParamName)}={Blank(item.Value)}{unit}{range}";
                }));
            var error = string.IsNullOrWhiteSpace(recipe.LoadErrorSummary) ? "" : $"，校验未通过（{recipe.LoadErrorSummary}）";
            lines.Add($"配方 {Blank(recipe.Name)}（机型 {machine}{error}）：{itemText}。");
        }
        return string.Join("\n", lines);
    }

    private static bool WantsOneDevice(string? deviceName)
    {
        var name = deviceName?.Trim() ?? "";
        return name.Length > 0 && name is not ("全厂" or "whole plant");
    }

    private static string BrandText(PlcBrand brand) => brand switch
    {
        PlcBrand.Siemens => "西门子",
        PlcBrand.ModbusTcp => "Modbus TCP",
        PlcBrand.Omron => "欧姆龙",
        PlcBrand.Keyence => "基恩士",
        PlcBrand.Inovance => "汇川",
        PlcBrand.AllenBradley => "罗克韦尔",
        PlcBrand.KeyenceHostLink => "Keyence (HostLink)",
        _ => "三菱",
    };

    private static string RunModeText(KanbanRunMode mode)
        => mode == KanbanRunMode.Viewer ? "展示模式" : "完整模式";

    private static string DataModeText(KanbanDataMode mode)
        => mode == KanbanDataMode.Remote ? "远程采集模式" : "本地采集模式";

    private static string Clock(TimeSpan time)
        => time.TotalHours >= 24 ? "24:00" : $"{time.Hours:00}:{time.Minutes:00}";

    private static string BoundText(double? value)
        => value.HasValue ? value.Value.ToString("0.###") : "不限";

    private static IEnumerable<string> AccountLines(IReadOnlyList<User> accounts)
    {
        if (accounts.Count == 0)
        {
            yield return "没有账号。";
            yield break;
        }

        foreach (var user in accounts)
        {
            if (string.IsNullOrWhiteSpace(user.Username))
                continue;
            var state = user.IsActive ? "启用" : "停用";
            yield return $"账号 {user.DisplayLabel.Trim()}，用户名 {user.Username.Trim()}，角色 {RoleText(user.Role)}，{state}。";
        }
    }

    private static IEnumerable<string> AuditLines(IReadOnlyList<AuditEntry> audits, string period = "今天")
    {
        if (audits.Count == 0)
        {
            yield return $"{period}没有审计记录。";
            yield break;
        }

        foreach (var entry in audits.OrderByDescending(entry => entry.Timestamp))
        {
            var who = string.IsNullOrWhiteSpace(entry.Operator) ? "未登录" : entry.Operator.Trim();
            var result = entry.Succeeded ? "成功" : "失败";
            var target = string.IsNullOrWhiteSpace(entry.TargetId) ? entry.TargetType : $"{entry.TargetType} {entry.TargetId}";
            yield return $"审计 {entry.Timestamp:yyyy-MM-dd HH:mm} {who} {entry.Action} {target} {result}。";
        }
    }

    private static string RoleText(UserRole role) => role switch
    {
        UserRole.Admin => "管理员",
        UserRole.Engineer => "工程师",
        _ => "操作员",
    };
}
