namespace MainAPP.Services;

/// <summary>故障案例状态：AI 自动生成或维修提交后未验证为待确认；验证设备恢复后为已确认（正式维修经验）。</summary>
public enum FaultCaseStatus
{
    Pending = 0,
    Confirmed = 1,
    Rejected = 2,
}

/// <summary>故障证据类型。</summary>
public enum FaultEvidenceType
{
    Alarm = 0,
    StatusTransition = 1,
    Production = 2,
    Diagnosis = 3,
    SimilarCase = 4,
    Manual = 5,
}

/// <summary>用户对故障案例 / AI 排查建议的反馈。</summary>
public enum CaseFeedbackVerdict
{
    Helpful = 0,
    NotHelpful = 1,
    WrongCause = 2,
}

/// <summary>AI_FaultCases：故障案例主记录。</summary>
public sealed record FaultCaseRecord
{
    public string CaseId { get; init; } = "";
    public string CustomerId { get; init; } = "";
    public string DeviceId { get; init; } = "";
    public string DeviceName { get; init; } = "";
    public string DeviceModel { get; init; } = "";
    public string IncidentId { get; init; } = "";
    public string IncidentSignature { get; init; } = "";
    public string FirstOutAlarmId { get; init; } = "";
    public string FirstOutAlarmName { get; init; } = "";
    public string AlarmNames { get; init; } = "";
    public FaultCaseStatus Status { get; init; } = FaultCaseStatus.Pending;
    /// <summary>来源：Auto（故障自动采集）/ Manual。</summary>
    public string Source { get; init; } = "Auto";
    /// <summary>AI 自动生成的诊断结论一律标记为待确认，只有经过验证的结果才转为正式维修经验。</summary>
    public bool IsAiGenerated { get; init; } = true;
    public string AiSuggestedCause { get; init; } = "";
    public double AiConfidence { get; init; }
    public string AiConclusion { get; init; } = "";
    /// <summary>排查建议（JSON 字符串数组）。</summary>
    public string Suggestions { get; init; } = "";
    public string ActualCause { get; init; } = "";
    public string Solution { get; init; } = "";
    public int? RepairDurationMinutes { get; init; }
    public DateTime OccurredAt { get; init; }
    public DateTime EndedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public DateTime? ConfirmedAt { get; init; }
    public string ConfirmedBy { get; init; } = "";
    public string KnowledgeVersion { get; init; } = "";
    public string Notes { get; init; } = "";
}

/// <summary>AI_FaultEvidence：故障证据（报警、状态、产量、诊断、资料）。</summary>
public sealed record FaultEvidenceRecord
{
    public long Id { get; init; }
    public string CaseId { get; init; } = "";
    public FaultEvidenceType Type { get; init; }
    public string Description { get; init; } = "";
    public string Source { get; init; } = "";
    public DateTime? ObservedAt { get; init; }
    public string Value { get; init; } = "";
}

/// <summary>AI_RepairActions：维修措施。</summary>
public sealed record FaultRepairActionRecord
{
    public long Id { get; init; }
    public string CaseId { get; init; } = "";
    public string Action { get; init; } = "";
    public string Technician { get; init; } = "";
    public DateTime PerformedAt { get; init; }
    public int? DurationMinutes { get; init; }
    public string Notes { get; init; } = "";
}

/// <summary>AI_RepairResults：维修结果（实际原因、解决方法、恢复验证）。</summary>
public sealed record FaultRepairResultRecord
{
    public long Id { get; init; }
    public string CaseId { get; init; } = "";
    public string ActualCause { get; init; } = "";
    public string Solution { get; init; } = "";
    public bool RecoveryVerified { get; init; }
    public int? DowntimeMinutes { get; init; }
    public string Notes { get; init; } = "";
    public string RepairedBy { get; init; } = "";
    public DateTime RepairedAt { get; init; }
}

/// <summary>AI_CaseFeedback：用户反馈。</summary>
public sealed record FaultCaseFeedbackRecord
{
    public long Id { get; init; }
    public string CaseId { get; init; } = "";
    public CaseFeedbackVerdict Verdict { get; init; }
    public string Comment { get; init; } = "";
    public string SubmittedBy { get; init; } = "";
    public DateTime SubmittedAt { get; init; }
}

/// <summary>AI_CaseSimilarity：当前案例与历史案例的相似关联。</summary>
public sealed record FaultSimilarityLink
{
    public long Id { get; init; }
    public string CaseId { get; init; } = "";
    public string RelatedCaseId { get; init; } = "";
    public double Similarity { get; init; }
    public bool DeviceMatch { get; init; }
    public double AlarmSimilarity { get; init; }
    public string Reason { get; init; } = "";
    public DateTime CreatedAt { get; init; }
}

/// <summary>AI_KnowledgeVersion：维修经验知识版本。</summary>
public sealed record FaultKnowledgeVersionRecord
{
    public long Id { get; init; }
    public string Version { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Summary { get; init; } = "";
    public int CaseCount { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>相似历史案例（带相似度与原因）。</summary>
public sealed record FaultSimilarCase(
    FaultCaseRecord Case,
    double Similarity,
    string Reason,
    bool DeviceMatch = false,
    double AlarmSimilarity = 0);

/// <summary>历史同类故障的原因分布统计。</summary>
public sealed record FaultCauseCount(string Cause, int Count);

/// <summary>过去 3 个月（默认 90 天）内相似故障的统计结果，只统计已确认案例的原因分布。</summary>
public sealed record FaultCaseStatistics
{
    public int WindowDays { get; init; } = 90;
    public int SimilarCount { get; init; }
    public int ConfirmedCount { get; init; }
    public IReadOnlyList<FaultCauseCount> Causes { get; init; } = [];
    public DateTime? LastOccurrenceAt { get; init; }
    public int? LastRepairDurationMinutes { get; init; }
    public double? AverageRepairDurationMinutes { get; init; }
}

/// <summary>故障维修经验分析结果（一次查询的完整输出）。</summary>
public sealed record FaultExperienceReport
{
    public FaultCaseRecord? Case { get; init; }
    public IReadOnlyList<FaultSimilarCase> SimilarCases { get; init; } = [];
    public FaultCaseStatistics Statistics { get; init; } = new();
    public IReadOnlyList<string> Suggestions { get; init; } = [];
    public IReadOnlyList<FaultEvidenceRecord> Evidence { get; init; } = [];
    public IReadOnlyList<KnowledgeSearchHit> RelatedManuals { get; init; } = [];
    public string Problem { get; init; } = "";
    public bool HasIncident => Case != null;
}

public sealed record FaultRepairActionResult(bool Success, FaultRepairActionRecord? Action, FaultCaseRecord? Case, string Message);

public sealed record FaultRepairResultOutcome(bool Success, FaultRepairResultRecord? Result, FaultCaseRecord? Case, string Message);

public sealed record FaultFeedbackOutcome(bool Success, FaultCaseFeedbackRecord? Feedback, string Message);

/// <summary>按案例编号或设备定位待处理案例的结果。</summary>
public sealed record FaultCaseLookup(bool Found, FaultCaseRecord? Case, string Problem);

/// <summary>维修经验库配置：统计窗口、相似度阈值等。</summary>
public sealed class FaultExperienceOptions
{
    /// <summary>历史统计时间窗：默认 3 个月（90 天）。</summary>
    public int WindowDays { get; set; } = 90;
    /// <summary>判定为相似案例的最低相似度（0~1）。</summary>
    public double MinSimilarity { get; set; } = 0.6;
    /// <summary>单次最多返回的相似案例数。</summary>
    public int MaxSimilarCases { get; set; } = 30;
    /// <summary>默认客户编号。</summary>
    public string DefaultCustomerId { get; set; } = "default";

    public FaultExperienceOptions Clone() => (FaultExperienceOptions)MemberwiseClone();
}
