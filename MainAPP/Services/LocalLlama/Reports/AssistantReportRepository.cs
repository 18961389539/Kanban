using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>交接班报告类型。</summary>
public enum AssistantReportType
{
    Shift = 0,
    Daily = 1,
    Weekly = 2,
}

/// <summary>一个班次/日报/周报的核心统计指标（与看板 OEE/停机口径一致）。</summary>
public sealed class AssistantReportMetrics
{
    public int Output { get; set; }
    public int OkCount { get; set; }
    public int NgCount { get; set; }
    /// <summary>合格率 0..1。</summary>
    public double PassRate { get; set; }
    /// <summary>理想产量（件，逐台独立计算后按产线拓扑汇总，供日报/周报按原始统计量重算 OEE）。</summary>
    public double IdealOutput { get; set; }
    /// <summary>综合 OEE 0..1（按全厂合格率 × 性能率 × 开动率汇总）。</summary>
    public double Oee { get; set; }
    /// <summary>停机分钟 = 报警时长 + 待机时长（不含离线）。</summary>
    public double DowntimeMinutes { get; set; }
    public int AlarmCount { get; set; }
    public double RunMinutes { get; set; }
    public double AlarmMinutes { get; set; }
    public double PausedMinutes { get; set; }
}

/// <summary>
/// 一份正式交接班报告（班次 / 日报 / 周报）。
/// Key 唯一标识一个班次实例或日期周期，保证每个班次只生成一次正式报告。
/// </summary>
public sealed class AssistantShiftReport
{
    public string Key { get; set; } = "";
    public AssistantReportType Type { get; set; }
    public string ShiftName { get; set; } = "";
    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }
    public DateTime GeneratedAt { get; set; }
    public bool IsOfficial { get; set; } = true;
    public bool IsBackfill { get; set; }
    public bool UsedLlm { get; set; }
    public AssistantReportMetrics Metrics { get; set; } = new();
    public AssistantReportMetrics? PreviousMetrics { get; set; }
    public List<string> Issues { get; set; } = [];
    public List<string> FocusPoints { get; set; } = [];
    public string Content { get; set; } = "";
    /// <summary>日报/周报汇总时引用的子报告 Key（班次/日报）。</summary>
    public List<string> SubReportKeys { get; set; } = [];
    /// <summary>由仓储从 SubReportKeys 还原，不落盘以避免 JSON 嵌套膨胀。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<AssistantShiftReport> SubReports { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public string Title => AssistantShiftReportVocabulary.Title(this);

    [System.Text.Json.Serialization.JsonIgnore]
    public string SourceLabel => (UsedLlm ? AssistantShiftReportVocabulary.GeneratedByLlm : AssistantShiftReportVocabulary.GeneratedByRule)
        + (IsBackfill ? " / " + AssistantShiftReportVocabulary.BackfillTag : "");
}

/// <summary>交接班报告本地存储集合。</summary>
public sealed class AssistantReportData
{
    public List<AssistantShiftReport> Reports { get; set; } = [];
}

/// <summary>
/// 交接班报告仓储：本地 JSON 持久化（Config/assistant_reports.json）、
/// 按 Key 幂等写入（每班仅一份正式报告）、历史查询与 Markdown/TXT/CSV 导出。
/// </summary>
public sealed class AssistantReportRepository
{
    public const string FileName = "assistant_reports.json";
    private const int MaxReports = 400;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly AppSettings _settings;
    private readonly object _gate = new();

    public AssistantReportRepository(AppSettings settings)
    {
        _settings = settings;
    }

    public string FilePath => _settings.GetFilePath(FileName);

    public string ExportDirectory => Path.Combine(AppSettings.DataRoot, _settings.ConfigDirectory, "Reports");

    /// <summary>读取全部历史报告（最新在前）。</summary>
    public IReadOnlyList<AssistantShiftReport> List(
        AssistantReportType? type = null,
        DateTime? from = null,
        DateTime? to = null,
        int limit = 100)
    {
        lock (_gate)
        {
            return Load().Reports
                .Where(item => item.IsOfficial
                    && (type is null || item.Type == type.Value)
                    && (from is null || item.PeriodEnd >= from.Value)
                    && (to is null || item.PeriodStart <= to.Value))
                .OrderByDescending(item => item.PeriodStart)
                .ThenByDescending(item => item.GeneratedAt)
                .Take(Math.Max(1, limit))
                .ToList();
        }
    }

    public AssistantShiftReport? GetByKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return null;
        lock (_gate)
        {
            return Load().Reports.FirstOrDefault(item =>
                string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool HasOfficial(string key) => GetByKey(key) is { IsOfficial: true };

    /// <summary>
    /// 幂等写入正式报告：同 Key 已存在时返回已有报告，不覆盖、不重复生成。
    /// </summary>
    public AssistantShiftReport AddOfficial(AssistantShiftReport report)
    {
        if (string.IsNullOrWhiteSpace(report.Key))
            throw new ArgumentException("Report key is required.", nameof(report));
        lock (_gate)
        {
            var data = Load();
            var existing = data.Reports.FirstOrDefault(item =>
                string.Equals(item.Key, report.Key, StringComparison.OrdinalIgnoreCase));
            if (existing is { IsOfficial: true })
                return existing;

            report.IsOfficial = true;
            if (string.IsNullOrEmpty(report.Content))
                report.Content = AssistantShiftReportVocabulary.FormatReport(report);
            if (existing != null)
                data.Reports.Remove(existing);
            data.Reports.Add(report);
            Trim(data);
            Save(data);
            return report;
        }
    }

    /// <summary>生成稳定的班次实例 Key：以班次实际起始时刻 + 班次名区分跨天实例。</summary>
    public static string ShiftKey(DateTime start, string shiftName)
        => $"SHIFT-{start:yyyyMMddHHmm}-{SanitizeKeyPart(shiftName)}";

    public static string DailyKey(DateTime date)
        => $"DAILY-{date:yyyyMMdd}";

    public static string WeeklyKey(DateTime weekStart)
        => $"WEEKLY-{weekStart:yyyyMMdd}";

    /// <summary>把报告保存到本机 Reports 目录，返回完整路径。</summary>
    public string Export(AssistantShiftReport report, string format = "md")
    {
        var normalized = (format ?? "md").Trim().ToLowerInvariant();
        if (normalized is not ("md" or "txt" or "csv"))
            throw new ArgumentException("Unsupported export format: " + format, nameof(format));

        Directory.CreateDirectory(ExportDirectory);
        var safeName = SanitizeKeyPart($"{AssistantShiftReportVocabulary.ExportFilePrefix}_{AssistantShiftReportVocabulary.ExportTypeName(report.Type)}_{report.PeriodStart:yyyyMMddHHmm}_{report.ShiftName}_{report.PeriodEnd:HHmm}");
        var path = Path.Combine(ExportDirectory, safeName + "." + normalized);
        var content = normalized switch
        {
            "csv" => AssistantShiftReportVocabulary.FormatCsvHeader() + "\n" + AssistantShiftReportVocabulary.FormatCsvRow(report),
            "txt" => report.Content,
            _ => "# " + AssistantShiftReportVocabulary.Title(report) + "\n\n" + report.Content,
        };
        var temp = path + ".tmp";
        File.WriteAllText(temp, content, new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
        return path;
    }

    private static string SanitizeKeyPart(string? value)
    {
        var text = (value ?? "").Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is '/' or '\\' or ':' or '|' or '?' or '*' or '"' or '<' or '>' || invalid.Contains(ch))
                builder.Append('_');
            else
                builder.Append(ch);
        }
        var result = builder.ToString().Trim('.', ' ');
        return result.Length == 0 ? "default" : result.Length > 60 ? result[..60] : result;
    }

    private static void Trim(AssistantReportData data)
    {
        if (data.Reports.Count <= MaxReports)
            return;
        data.Reports = data.Reports
            .OrderByDescending(item => item.GeneratedAt)
            .Take(MaxReports)
            .ToList();
    }

    private static AssistantReportData Hydrate(AssistantReportData data)
    {
        var byKey = data.Reports.ToDictionary(item => item.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var report in data.Reports)
        {
            report.SubReports = report.SubReportKeys
                .Where(key => byKey.ContainsKey(key))
                .Select(key => byKey[key])
                .ToList();
        }
        return data;
    }

    private AssistantReportData Load()
    {
        var path = FilePath;
        if (!File.Exists(path))
            return new AssistantReportData();
        try
        {
            return Hydrate(JsonSerializer.Deserialize<AssistantReportData>(File.ReadAllText(path), JsonOptions)
                ?? new AssistantReportData());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AssistantReportData();
        }
    }

    private void Save(AssistantReportData data)
    {
        var path = FilePath;
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(data, JsonOptions), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }
}
