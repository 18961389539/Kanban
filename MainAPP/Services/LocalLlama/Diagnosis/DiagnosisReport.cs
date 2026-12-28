using System.IO;
using System.Text.Json;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>根因分析的结论类型。</summary>
public enum DiagnosisConclusion
{
    /// <summary>时间范围内没有报警事件。</summary>
    NoIncident = 0,

    /// <summary>证据不足，无法确定根本原因。</summary>
    Insufficient = 1,

    /// <summary>已给出候选原因（推测或已确认）。</summary>
    Determined = 2,
}

/// <summary>诊断结果四级置信等级：数据不足 / 疑似原因 / 高度相关 / 已确认。</summary>
public enum DiagnosisLevel
{
    /// <summary>缺少判断依据。</summary>
    InsufficientData = 0,
    /// <summary>规则或报警时序支持。</summary>
    Suspected = 1,
    /// <summary>多项独立证据支持。</summary>
    HighlyCorrelated = 2,
    /// <summary>本次故障经过人工确认。</summary>
    Confirmed = 3,
}

/// <summary>候选原因状态：区分数据不足、推测/疑似原因、高度相关与人工已确认。</summary>
public enum CauseStatus
{
    InsufficientData = -1,
    Suspected = 0,
    Confirmed = 1,
    HighlyCorrelated = 2,
}

/// <summary>故障事件时间轴条目类型。</summary>
public enum DiagnosisTimelineKind
{
    Alarm = 0,
    Recovery = 1,
    StatusChange = 2,
}

/// <summary>故障事件时间轴上的一条记录。</summary>
public sealed record DiagnosisTimelineItem(
    DateTime Time,
    DiagnosisTimelineKind Kind,
    string Label,
    string Detail,
    bool IsFirstOut = false,
    double OffsetSeconds = 0);

/// <summary>归入同一报警事件的一条触发报警。</summary>
public sealed record AlarmOccurrence(
    string AlarmId,
    string AlarmName,
    DateTime Time,
    bool IsFirstOut,
    double OffsetSeconds);

/// <summary>由时间窗口聚类得到的一次报警事件（同一故障产生的连续报警归为一组）。</summary>
public sealed record AlarmIncident
{
    public string Id { get; init; } = "";
    public string DeviceId { get; init; } = "";
    public string DeviceName { get; init; } = "";
    public DateTime StartTime { get; init; }
    public DateTime EndTime { get; init; }
    public IReadOnlyList<AlarmOccurrence> Alarms { get; init; } = [];
    public IReadOnlyList<DiagnosisTimelineItem> Timeline { get; init; } = [];
    public string FirstOutAlarmId { get; init; } = "";
    public string FirstOutAlarmName { get; init; } = "";
    public DateTime FirstOutTime { get; init; }
    /// <summary>报警序列签名（按时间顺序的报警 Id 串），用于反馈匹配与重复序列识别。</summary>
    public string Signature { get; init; } = "";
    public bool IsOngoing { get; init; }
    public int AlarmCount => Alarms.Count;
}

/// <summary>带证据的候选根因。</summary>
public sealed record CandidateCause
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public CauseStatus Status { get; init; }
    /// <summary>0~1 的置信度，仅用于展示排序，不代表统计保证。</summary>
    public double Confidence { get; init; }
    public double Score { get; init; }
    public IReadOnlyList<DiagnosisEvidence> Evidence { get; init; } = [];
    public IReadOnlyList<string> RecommendedChecks { get; init; } = [];
    /// <summary>来源：feedback（维修反馈确认）/ statistics（历史统计与规则推断）。</summary>
    public string Source { get; init; } = "";
    public bool IsConfirmed => Status == CauseStatus.Confirmed;
}

/// <summary>一次报警根因分析的完整报告。</summary>
public sealed record DiagnosisReport
{
    public string IncidentId { get; init; } = "";
    public string DeviceId { get; init; } = "";
    public string DeviceName { get; init; } = "";
    public DateTime GeneratedAt { get; init; }
    public DateTime From { get; init; }
    public DateTime To { get; init; }
    public DiagnosisConclusion Conclusion { get; init; }
    public AlarmIncident? Incident { get; init; }
    public IReadOnlyList<DiagnosisTimelineItem> Timeline => Incident?.Timeline ?? [];
    public IReadOnlyList<CandidateCause> Candidates { get; init; } = [];
    public string ConclusionText { get; init; } = "";
    public string Summary { get; init; } = "";
    public string? FirstOutAlarmName => Incident?.FirstOutAlarmName;
    public bool IsSufficient => Conclusion == DiagnosisConclusion.Determined;
    public bool HasConfirmedCause => Candidates.Any(candidate => candidate.Status == CauseStatus.Confirmed);
    public CandidateCause? PrimaryCandidate => Candidates.FirstOrDefault();
    public DiagnosisLevel Level => Conclusion != DiagnosisConclusion.Determined || PrimaryCandidate == null
        ? DiagnosisLevel.InsufficientData
        : PrimaryCandidate.Status switch
        {
            CauseStatus.Confirmed => DiagnosisLevel.Confirmed,
            CauseStatus.HighlyCorrelated => DiagnosisLevel.HighlyCorrelated,
            CauseStatus.Suspected => DiagnosisLevel.Suspected,
            _ => DiagnosisLevel.InsufficientData,
        };

    public static DiagnosisReport NoIncident(DateTime from, DateTime to, DateTime now, string deviceName = "")
        => new()
        {
            DeviceName = deviceName,
            GeneratedAt = now,
            From = from,
            To = to,
            Conclusion = DiagnosisConclusion.NoIncident,
            ConclusionText = AssistantDiagnosisVocabulary.ConclusionNoIncident,
            Summary = AssistantDiagnosisVocabulary.ConclusionNoIncident,
        };
}

/// <summary>维修人员反馈记录：把真实故障原因关联到设备与报警事件签名。</summary>
public sealed class DiagnosisFeedbackRecord
{
    public string Id { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public string IncidentId { get; set; } = "";
    public string Signature { get; set; } = "";
    public string FirstOutAlarmId { get; set; } = "";
    public string FirstOutAlarmName { get; set; } = "";
    public string ConfirmedCause { get; set; } = "";
    public string Notes { get; set; } = "";
    public string ReportedBy { get; set; } = "";
    public DateTime ReportedAt { get; set; }
    public string DedupeKey { get; set; } = "";
}

/// <summary>提交反馈时解析出的目标事件信息。</summary>
public sealed record DiagnosisFeedbackTarget(
    string IncidentId,
    string Signature,
    string FirstOutAlarmId,
    string FirstOutAlarmName,
    DateTime? StartTime);

/// <summary>根因反馈的本地持久化（配置目录下 diagnosis_feedback.json）。</summary>
public sealed class DiagnosisFeedbackStore
{
    public const string FileName = "diagnosis_feedback.json";
    public static readonly TimeSpan DedupeWindow = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private sealed class FeedbackData
    {
        public List<DiagnosisFeedbackRecord> Records { get; set; } = [];
    }

    private readonly AppSettings _settings;
    private readonly object _gate = new();

    public DiagnosisFeedbackStore(AppSettings settings)
    {
        _settings = settings;
    }

    public string FilePath => _settings.GetFilePath(FileName);

    public IReadOnlyList<DiagnosisFeedbackRecord> Snapshot()
    {
        lock (_gate)
        {
            return Load().Records.ToList();
        }
    }

    public DiagnosisFeedbackRecord? FindRecent(string dedupeKey, DateTime now)
    {
        if (string.IsNullOrEmpty(dedupeKey))
            return null;
        lock (_gate)
        {
            foreach (var record in Load().Records.AsEnumerable().Reverse())
            {
                if (!string.Equals(record.DedupeKey, dedupeKey, StringComparison.Ordinal))
                    continue;
                var delta = now - record.ReportedAt;
                if (delta >= -DedupeWindow && delta <= DedupeWindow)
                    return record;
            }

            return null;
        }
    }

    public DiagnosisFeedbackRecord Add(DiagnosisFeedbackRecord draft, DateTime now)
    {
        lock (_gate)
        {
            var data = Load();
            draft.Id = AssistantActionStore.NextId("DF", now, data.Records.Select(record => record.Id));
            if (draft.ReportedAt == default)
                draft.ReportedAt = now;
            data.Records.Add(draft);
            Save(data);
            return draft;
        }
    }

    /// <summary>
    /// 查找与报警事件相关的维修反馈：设备相同，且事件编号、报警序列签名或首发报警任一匹配。
    /// 事件编号/签名一致视为同一事件的精确反馈，仅首发报警一致视为历史相关反馈。
    /// </summary>
    public IReadOnlyList<DiagnosisFeedbackRecord> FindForIncident(AlarmIncident incident)
    {
        lock (_gate)
        {
            return Load().Records
                .Where(record => string.Equals(record.DeviceId, incident.DeviceId, StringComparison.OrdinalIgnoreCase))
                .Where(record =>
                    (!string.IsNullOrEmpty(record.IncidentId) && string.Equals(record.IncidentId, incident.Id, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrEmpty(record.Signature) && string.Equals(record.Signature, incident.Signature, StringComparison.Ordinal))
                    || (!string.IsNullOrEmpty(record.FirstOutAlarmId) && string.Equals(record.FirstOutAlarmId, incident.FirstOutAlarmId, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(record => record.ReportedAt)
                .ToList();
        }
    }

    /// <summary>
    /// 仅当反馈记录明确指向本次故障事件编号（IncidentId）时，才视为本次故障已人工确认；
    /// 历史同序列签名/同首发报警仅作历史经验参考，不得直接自动确认本次故障。
    /// </summary>
    public static bool IsExactMatch(DiagnosisFeedbackRecord record, AlarmIncident incident)
        => !string.IsNullOrEmpty(record.IncidentId)
           && string.Equals(record.IncidentId, incident.Id, StringComparison.OrdinalIgnoreCase);

    /// <summary>历史同报警序列签名反馈（非本次故障事件）。</summary>
    public static bool IsSignatureMatch(DiagnosisFeedbackRecord record, AlarmIncident incident)
        => !IsExactMatch(record, incident)
           && !string.IsNullOrEmpty(record.Signature)
           && string.Equals(record.Signature, incident.Signature, StringComparison.Ordinal);

    private FeedbackData Load()
    {
        var path = FilePath;
        if (!File.Exists(path))
            return new FeedbackData();
        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<FeedbackData>(json, JsonOptions) ?? new FeedbackData();
        }
        catch (IOException)
        {
            return new FeedbackData();
        }
        catch (UnauthorizedAccessException)
        {
            return new FeedbackData();
        }
        catch (JsonException)
        {
            return new FeedbackData();
        }
    }

    private void Save(FeedbackData data)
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

/// <summary>报警根因分析的可调参数。</summary>
public sealed class DiagnosisOptions
{
    /// <summary>相邻报警间隔不超过该值则归入同一事件（事件时间窗口聚类）。</summary>
    public TimeSpan GroupingWindow { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>事件结束后继续向后收纳恢复事件与状态切换的时长。</summary>
    public TimeSpan RecoveryTail { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>事件开始前向前收纳状态切换的时长。</summary>
    public TimeSpan StatusLead { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>历史基线回看天数。</summary>
    public int LookbackDays { get; set; } = 14;

    /// <summary>参与历史统计的最大历史事件数。</summary>
    public int MaxHistoricalIncidents { get; set; } = 300;

    /// <summary>序列相似度阈值。</summary>
    public double MinSequenceSimilarity { get; set; } = 0.6;

    /// <summary>判定为显著共现的最少同时出现次数。</summary>
    public int MinCoOccurrenceSamples { get; set; } = 2;

    /// <summary>条件概率显著阈值。</summary>
    public double MinConditionalProbability { get; set; } = 0.5;

    /// <summary>时间轴最多展示的条目数。</summary>
    public int MaxTimelineItems { get; set; } = 30;

    /// <summary>一次分析最多处理的报警事件数。</summary>
    public int MaxIncidentsInRange { get; set; } = 50;

    public DiagnosisOptions Clone() => (DiagnosisOptions)MemberwiseClone();
}
