namespace MainAPP.Services;

/// <summary>异常严重度（与界面颜色/排序对应）。</summary>
public enum AnomalySeverity
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3,
}

/// <summary>十类主动异常检测规则。</summary>
public enum AnomalyRuleKind
{
    ProductionDrop = 0,
    CycleTimeIncrease = 1,
    OeeDrop = 2,
    AlarmFrequency = 3,
    LongDowntime = 4,
    MicroStops = 5,
    YieldDrop = 6,
    WorkOrderBehind = 7,
    CommunicationLoss = 8,
    DataFrozen = 9,
}

/// <summary>异常事件携带的一项指标（观测值与基线值）。</summary>
public sealed record AnomalyMetric(string Name, double Observed, double? Baseline, string Unit);

/// <summary>
/// 已确认的异常事件。由本地 C# 规则与统计计算产生，Severity 在构造时由
/// <see cref="AnomalySeverityEvaluator"/> 评估，Explanation 由通知服务在确认后补充
/// （大模型不可用时保留规则兜底解释）。
/// </summary>
public sealed record AnomalyEvent
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public AnomalyRuleKind Rule { get; init; }

    public string DeviceId { get; init; } = string.Empty;

    public string DeviceName { get; init; } = string.Empty;

    public DateTime DetectedAt { get; init; }

    public DateTime WindowStart { get; init; }

    public DateTime WindowEnd { get; init; }

    public AnomalySeverity Severity { get; init; } = AnomalySeverity.Medium;

    public string Title { get; init; } = string.Empty;

    public string Summary { get; init; } = string.Empty;

    /// <summary>原因解释与排查建议（大模型生成或规则兜底）。</summary>
    public string Explanation { get; init; } = string.Empty;

    /// <summary>本次解释是否来自大模型（false 表示使用规则兜底）。</summary>
    public bool UsedLlm { get; init; }

    /// <summary>去重签名：同一设备同一规则下用于区分不同来源（如报警 Id、工单号），不随时间变化。</summary>
    public string Signature { get; init; } = string.Empty;

    public IReadOnlyList<AnomalyMetric> Metrics { get; init; } = [];

    public IReadOnlyList<string> Evidence { get; init; } = [];

    /// <summary>用户点击「分析原因」时向 AI 助手提出的问题。</summary>
    public string ActionQuestion { get; init; } = string.Empty;

    public bool IsIgnored { get; init; }
}

/// <summary>数据量不足时返回的基线不可用提示（明确告知用户无法建立基线）。</summary>
public sealed record BaselineNotice(
    AnomalyRuleKind Rule,
    string DeviceId,
    string DeviceName,
    int SampleCount,
    int RequiredSamples,
    string Message,
    DateTime DetectedAt);

/// <summary>一次检测的完整结果：成立的异常事件 + 基线不可用提示。</summary>
public sealed record AnomalyEvaluation(
    IReadOnlyList<AnomalyEvent> Events,
    IReadOnlyList<BaselineNotice> BaselineNotices)
{
    public static AnomalyEvaluation Empty { get; } = new([], []);
}
