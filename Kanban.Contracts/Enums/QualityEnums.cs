namespace Kanban.Contracts.Enums;

/// <summary>质量检验类型：来料 / 过程 / 成品 / 出货 / 首件。</summary>
public enum QualityInspectionType
{
    IQC = 0,
    IPQC = 1,
    FQC = 2,
    OQC = 3,
    FirstArticle = 4,
}

/// <summary>检验单状态：开单检验中 / 已关闭 / 已作废。</summary>
public enum QualityInspectionStatus
{
    Open = 0,
    Closed = 1,
    Void = 2,
}

/// <summary>单项或整单判定结果：待判定 / 合格 / 不合格。</summary>
public enum QualityInspectionResult
{
    Pending = 0,
    Pass = 1,
    Fail = 2,
}

/// <summary>不良处置单（NCR）状态。</summary>
public enum NonconformanceStatus
{
    Open = 0,
    InProgress = 1,
    Closed = 2,
}

/// <summary>不良处置方式：待定 / 返工 / 报废 / 让步接收 / 退货。</summary>
public enum NonconformanceDisposition
{
    Pending = 0,
    Rework = 1,
    Scrap = 2,
    Concession = 3,
    Return = 4,
}

/// <summary>不良严重度：轻微 / 主要 / 严重。</summary>
public enum NonconformanceSeverity
{
    Minor = 0,
    Major = 1,
    Critical = 2,
}
