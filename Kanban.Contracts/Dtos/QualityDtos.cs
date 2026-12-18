using Kanban.Contracts.Enums;

namespace Kanban.Contracts.Dtos;

/// <summary>检验项（特性）DTO：规格上下限 + 测量值序列 + 自动判定结果。</summary>
public sealed record QualityInspectionItemDto
{
    public int Id { get; init; }
    public string ItemName { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public double? Nominal { get; init; }
    public double? LowerLimit { get; init; }
    public double? UpperLimit { get; init; }

    /// <summary>测量值序列（同一样本可重复测量多次，供 SPC 计算）。</summary>
    public List<double> Measurements { get; init; } = [];

    /// <summary>单项结果：待判定 / 合格 / 不合格（由服务端按规格限自动判定）。</summary>
    public QualityInspectionResult Result { get; init; }

    public string? Remark { get; init; }
}

/// <summary>质量检验单 DTO（含检验项与测量值）。</summary>
public sealed record QualityInspectionDto
{
    public int Id { get; init; }

    /// <summary>检验单号（为空时由服务端按日期生成 QI-yyyyMMdd-NNN）。</summary>
    public string InspectionNo { get; init; } = string.Empty;

    public QualityInspectionType Type { get; init; } = QualityInspectionType.IPQC;
    public string DeviceId { get; init; } = string.Empty;
    public string DeviceName { get; init; } = string.Empty;
    public int? WorkOrderId { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public string? BatchNo { get; init; }
    public string? Sn { get; init; }
    public int SampleSize { get; init; }

    public QualityInspectionStatus Status { get; init; } = QualityInspectionStatus.Open;

    /// <summary>整单判定：任一检验项不合格则不合格；全部合格才合格；否则待判定。</summary>
    public QualityInspectionResult Result { get; init; }

    public string Inspector { get; init; } = string.Empty;
    public string? Remark { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public DateTime? ClosedAt { get; init; }

    public List<QualityInspectionItemDto> Items { get; init; } = [];
}

/// <summary>检验单分页查询请求。</summary>
public sealed record QualityInspectionQueryRequest
{
    public string? DeviceId { get; init; }
    public QualityInspectionType? Type { get; init; }
    public QualityInspectionStatus? Status { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }

    /// <summary>模糊匹配：检验单号 / 产品编码 / 批次 / SN / 检验员 / 设备名称。</summary>
    public string? Keyword { get; init; }

    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}

/// <summary>检验单分页查询响应（Items 按创建时间倒序）。</summary>
public sealed record QualityInspectionQueryResponse
{
    public int Total { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public List<QualityInspectionDto> Items { get; init; } = [];
}

/// <summary>不良处置单（Nonconformance Report）DTO。</summary>
public sealed record NonconformanceDto
{
    public int Id { get; init; }

    /// <summary>处置单号（为空时由服务端生成 NCR-yyyyMMdd-NNN）。</summary>
    public string NcrNo { get; init; } = string.Empty;

    /// <summary>关联检验单 Id（可空：巡检/客户投诉等无检验单来源）。</summary>
    public int? InspectionId { get; init; }

    /// <summary>关联检验项名称（冗余快照，便于列表展示）。</summary>
    public string? ItemName { get; init; }

    public string DeviceId { get; init; } = string.Empty;
    public string DeviceName { get; init; } = string.Empty;
    public string? Sn { get; init; }
    public string? BatchNo { get; init; }
    public string? ProductCode { get; init; }

    public string DefectName { get; init; } = string.Empty;
    public string? Description { get; init; }
    public NonconformanceSeverity Severity { get; init; } = NonconformanceSeverity.Minor;
    public int Qty { get; init; } = 1;
    public NonconformanceDisposition Disposition { get; init; } = NonconformanceDisposition.Pending;
    public NonconformanceStatus Status { get; init; } = NonconformanceStatus.Open;

    public string? Owner { get; init; }
    public string? RootCause { get; init; }
    public string? Action { get; init; }
    public string? CreatedBy { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public DateTime? ClosedAt { get; init; }
}

/// <summary>不良处置单分页查询请求。</summary>
public sealed record NonconformanceQueryRequest
{
    public string? DeviceId { get; init; }
    public NonconformanceStatus? Status { get; init; }
    public NonconformanceDisposition? Disposition { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }

    /// <summary>模糊匹配：NCR 单号 / 缺陷名称 / 设备名称 / 批次 / SN。</summary>
    public string? Keyword { get; init; }

    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}

/// <summary>不良处置单分页查询响应（Items 按创建时间倒序）。</summary>
public sealed record NonconformanceQueryResponse
{
    public int Total { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public List<NonconformanceDto> Items { get; init; } = [];
}

/// <summary>质量概览查询请求（时间窗默认最近 30 天；DeviceId 为空表示全厂）。</summary>
public sealed record QualityOverviewRequest
{
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public string? DeviceId { get; init; }
}

/// <summary>分组计数统计行（处置方式分布 / 缺陷排行）。</summary>
public sealed record QualityCountStatDto
{
    public string Name { get; init; } = string.Empty;
    public int Count { get; init; }
}

/// <summary>过程能力行（按 设备 + 检验项 聚合窗口内全部测量值计算）。</summary>
public sealed record QualityCapabilityRowDto
{
    public string DeviceId { get; init; } = string.Empty;
    public string DeviceName { get; init; } = string.Empty;
    public string ItemName { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public double? LowerLimit { get; init; }
    public double? UpperLimit { get; init; }
    public int SampleCount { get; init; }
    public double Mean { get; init; }
    public double StdDev { get; init; }
    public double? Cp { get; init; }
    public double? Cpk { get; init; }
    public int OutOfSpecCount { get; init; }
    public int EstimatedPpm { get; init; }
}

/// <summary>每日检验趋势点。</summary>
public sealed record QualityTrendPointDto
{
    public DateTime Date { get; init; }
    public int Inspections { get; init; }
    public int Passed { get; init; }
    public int Failed { get; init; }
    public int Nonconformances { get; init; }
}

/// <summary>质量概览统计（检验合格率、NCR 分布、过程能力与每日趋势）。</summary>
public sealed record QualityOverviewDto
{
    public DateTime From { get; init; }
    public DateTime To { get; init; }

    public int InspectionCount { get; init; }
    public int PassCount { get; init; }
    public int FailCount { get; init; }
    public int PendingCount { get; init; }
    public int OpenInspectionCount { get; init; }

    /// <summary>检验合格率 = 合格单数 / (合格单数 + 不合格单数)；无已判定检验单时为 0。</summary>
    public double PassRate { get; init; }

    public int NonconformanceCount { get; init; }
    public int OpenNonconformanceCount { get; init; }
    public int NonconformanceQty { get; init; }

    public List<QualityCountStatDto> DispositionStats { get; init; } = [];
    public List<QualityCountStatDto> TopDefects { get; init; } = [];
    public List<QualityCapabilityRowDto> Capabilities { get; init; } = [];
    public List<QualityTrendPointDto> Trend { get; init; } = [];
}
