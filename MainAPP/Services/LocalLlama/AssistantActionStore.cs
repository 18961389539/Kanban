using System.Globalization;
using System.IO;
using System.Text.Json;
using Kanban.Collector.Core.Services;

namespace MainAPP.Services;

/// <summary>维修工单记录（由 create_maintenance_order 业务工具创建）。</summary>
public sealed class MaintenanceOrderRecord
{
    public string Id { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Priority { get; set; } = "normal";
    public string Status { get; set; } = "Open";
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string DedupeKey { get; set; } = "";
}

/// <summary>维修备注记录（可挂在维修工单或设备上）。</summary>
public sealed class MaintenanceNoteRecord
{
    public string Id { get; set; } = "";
    public string OrderId { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public string Content { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string DedupeKey { get; set; } = "";
}

/// <summary>质量调查记录（由 create_quality_investigation 业务工具创建）。</summary>
public sealed class QualityInvestigationRecord
{
    public string Id { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public string Issue { get; set; } = "";
    public string Description { get; set; } = "";
    public string Severity { get; set; } = "medium";
    public string Status { get; set; } = "Open";
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string DedupeKey { get; set; } = "";
}

/// <summary>跟进任务记录（由 create_followup_task 业务工具创建）。</summary>
public sealed class FollowupTaskRecord
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public string DueDate { get; set; } = "";
    public string Assignee { get; set; } = "";
    public string Status { get; set; } = "Open";
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string DedupeKey { get; set; } = "";
}

/// <summary>分析报告记录（由 save_analysis_report 业务工具保存）。</summary>
public sealed class AnalysisReportRecord
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public string Period { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string DedupeKey { get; set; } = "";
}

/// <summary>AI 业务写入的持久化数据集合（assistant_actions.json）。</summary>
public sealed class AssistantActionData
{
    public List<MaintenanceOrderRecord> MaintenanceOrders { get; set; } = [];
    public List<MaintenanceNoteRecord> MaintenanceNotes { get; set; } = [];
    public List<QualityInvestigationRecord> QualityInvestigations { get; set; } = [];
    public List<FollowupTaskRecord> FollowupTasks { get; set; } = [];
    public List<AnalysisReportRecord> AnalysisReports { get; set; } = [];
}

/// <summary>
/// AI 业务写入的本地存储（配置目录下 assistant_actions.json）：
/// 只被明确的业务工具调用，不暴露通用 SQL 写入；带编号生成与 24 小时幂等查重。
/// </summary>
public sealed class AssistantActionStore
{
    public const string FileName = "assistant_actions.json";
    public static readonly TimeSpan DedupeWindow = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly AppSettings _settings;
    private readonly object _gate = new();

    public AssistantActionStore(AppSettings settings)
    {
        _settings = settings;
    }

    public string FilePath => _settings.GetFilePath(FileName);

    public AssistantActionData Snapshot()
    {
        lock (_gate)
        {
            return Load();
        }
    }

    // ── 维修工单 ──

    public MaintenanceOrderRecord? FindMaintenanceOrder(string id)
    {
        lock (_gate)
        {
            return Load().MaintenanceOrders.FirstOrDefault(item =>
                string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        }
    }

    public MaintenanceOrderRecord? FindRecentMaintenanceOrder(string dedupeKey, DateTime now)
    {
        lock (_gate)
        {
            return FindRecent(Load().MaintenanceOrders, item => item.DedupeKey, item => item.CreatedAt, dedupeKey, now);
        }
    }

    public string PeekMaintenanceOrderId(DateTime now)
    {
        lock (_gate)
        {
            return NextId("MO", now, Load().MaintenanceOrders.Select(item => item.Id));
        }
    }

    public MaintenanceOrderRecord AddMaintenanceOrder(MaintenanceOrderRecord draft, DateTime now)
    {
        lock (_gate)
        {
            var data = Load();
            draft.Id = NextId("MO", now, data.MaintenanceOrders.Select(item => item.Id));
            if (draft.CreatedAt == default)
                draft.CreatedAt = now;
            data.MaintenanceOrders.Add(draft);
            Save(data);
            return draft;
        }
    }

    // ── 维修备注 ──

    public IReadOnlyList<MaintenanceNoteRecord> GetMaintenanceNotes(string? orderId, string? deviceId)
    {
        lock (_gate)
        {
            var notes = Load().MaintenanceNotes;
            if (!string.IsNullOrEmpty(orderId))
            {
                return notes.Where(item =>
                    string.Equals(item.OrderId, orderId, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            if (!string.IsNullOrEmpty(deviceId))
            {
                return notes.Where(item =>
                    string.IsNullOrEmpty(item.OrderId)
                    && string.Equals(item.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            return [];
        }
    }

    public MaintenanceNoteRecord? FindRecentMaintenanceNote(string dedupeKey, DateTime now)
    {
        lock (_gate)
        {
            return FindRecent(Load().MaintenanceNotes, item => item.DedupeKey, item => item.CreatedAt, dedupeKey, now);
        }
    }

    public MaintenanceNoteRecord AddMaintenanceNote(MaintenanceNoteRecord draft, DateTime now)
    {
        lock (_gate)
        {
            var data = Load();
            draft.Id = NextId("MN", now, data.MaintenanceNotes.Select(item => item.Id));
            if (draft.CreatedAt == default)
                draft.CreatedAt = now;
            data.MaintenanceNotes.Add(draft);
            Save(data);
            return draft;
        }
    }

    // ── 质量调查 ──

    public QualityInvestigationRecord? FindOpenQualityInvestigation(string deviceId, string issue)
    {
        lock (_gate)
        {
            return Load().QualityInvestigations.FirstOrDefault(item =>
                string.Equals(item.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Status, "Open", StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Issue, issue, StringComparison.OrdinalIgnoreCase));
        }
    }

    public QualityInvestigationRecord? FindRecentQualityInvestigation(string dedupeKey, DateTime now)
    {
        lock (_gate)
        {
            return FindRecent(Load().QualityInvestigations, item => item.DedupeKey, item => item.CreatedAt, dedupeKey, now);
        }
    }

    public string PeekQualityInvestigationId(DateTime now)
    {
        lock (_gate)
        {
            return NextId("QI", now, Load().QualityInvestigations.Select(item => item.Id));
        }
    }

    public QualityInvestigationRecord AddQualityInvestigation(QualityInvestigationRecord draft, DateTime now)
    {
        lock (_gate)
        {
            var data = Load();
            draft.Id = NextId("QI", now, data.QualityInvestigations.Select(item => item.Id));
            if (draft.CreatedAt == default)
                draft.CreatedAt = now;
            data.QualityInvestigations.Add(draft);
            Save(data);
            return draft;
        }
    }

    // ── 跟进任务 ──

    public FollowupTaskRecord? FindRecentFollowupTask(string dedupeKey, DateTime now)
    {
        lock (_gate)
        {
            return FindRecent(Load().FollowupTasks, item => item.DedupeKey, item => item.CreatedAt, dedupeKey, now);
        }
    }

    public string PeekFollowupTaskId(DateTime now)
    {
        lock (_gate)
        {
            return NextId("FT", now, Load().FollowupTasks.Select(item => item.Id));
        }
    }

    public FollowupTaskRecord AddFollowupTask(FollowupTaskRecord draft, DateTime now)
    {
        lock (_gate)
        {
            var data = Load();
            draft.Id = NextId("FT", now, data.FollowupTasks.Select(item => item.Id));
            if (draft.CreatedAt == default)
                draft.CreatedAt = now;
            data.FollowupTasks.Add(draft);
            Save(data);
            return draft;
        }
    }

    // ── 分析报告 ──

    public AnalysisReportRecord? FindRecentAnalysisReport(string dedupeKey, DateTime now)
    {
        lock (_gate)
        {
            return FindRecent(Load().AnalysisReports, item => item.DedupeKey, item => item.CreatedAt, dedupeKey, now);
        }
    }

    public string PeekAnalysisReportId(DateTime now)
    {
        lock (_gate)
        {
            return NextId("RP", now, Load().AnalysisReports.Select(item => item.Id));
        }
    }

    public AnalysisReportRecord AddAnalysisReport(AnalysisReportRecord draft, DateTime now)
    {
        lock (_gate)
        {
            var data = Load();
            draft.Id = NextId("RP", now, data.AnalysisReports.Select(item => item.Id));
            if (draft.CreatedAt == default)
                draft.CreatedAt = now;
            data.AnalysisReports.Add(draft);
            Save(data);
            return draft;
        }
    }

    public static string NextId(string prefix, DateTime now, IEnumerable<string> existingIds)
    {
        var head = $"{prefix}-{now:yyyyMMdd}-";
        var max = 0;
        foreach (var id in existingIds)
        {
            if (string.IsNullOrEmpty(id) || !id.StartsWith(head, StringComparison.OrdinalIgnoreCase))
                continue;
            if (int.TryParse(id[head.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > max)
                max = number;
        }

        return head + (max + 1).ToString("000", CultureInfo.InvariantCulture);
    }

    private static T? FindRecent<T>(
        IEnumerable<T> items,
        Func<T, string> key,
        Func<T, DateTime> at,
        string dedupeKey,
        DateTime now)
        where T : class
    {
        if (string.IsNullOrEmpty(dedupeKey))
            return null;
        foreach (var item in items.Reverse())
        {
            if (!string.Equals(key(item), dedupeKey, StringComparison.Ordinal))
                continue;
            var delta = now - at(item);
            if (delta >= -DedupeWindow && delta <= DedupeWindow)
                return item;
        }

        return null;
    }

    private AssistantActionData Load()
    {
        var path = FilePath;
        if (!File.Exists(path))
            return new AssistantActionData();
        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<AssistantActionData>(json, JsonOptions) ?? new AssistantActionData();
        }
        catch (IOException)
        {
            return new AssistantActionData();
        }
        catch (UnauthorizedAccessException)
        {
            return new AssistantActionData();
        }
        catch (JsonException)
        {
            return new AssistantActionData();
        }
    }

    private void Save(AssistantActionData data)
    {
        var path = FilePath;
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(data, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }
}
