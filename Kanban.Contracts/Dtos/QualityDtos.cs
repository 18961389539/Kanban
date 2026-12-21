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

    /// <summary>批量（Lot）大小（抽样方案输入，可空）。</summary>
    public int? LotSize { get; init; }

    /// <summary>接收质量限 AQL（百分比，如 2.5 表示 2.5%，可空）。</summary>
    public double? Aql { get; init; }

    /// <summary>接收数 Ac（可空；填写时须与 Re 成对且 Re = Ac + 1）。</summary>
    public int? AcceptanceNumber { get; init; }

    /// <summary>拒收数 Re（可空）。</summary>
    public int? RejectionNumber { get; init; }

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

/// <summary>检验标准（规格）模板：可复用的一组检验项规格（不含测量值）。</summary>
public sealed record QualitySpecTemplateDto
{
    public string Name { get; init; } = string.Empty;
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

    /// <summary>仅未关闭（Status = Open）；与 Status 同时提供时两者同时生效。</summary>
    public bool UnclosedOnly { get; init; }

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

    /// <summary>仅查询关联到指定检验单的 NCR（检验单 → NCR 互跳/追溯）。</summary>
    public int? InspectionId { get; init; }

    public NonconformanceStatus? Status { get; init; }
    public NonconformanceDisposition? Disposition { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }

    /// <summary>模糊匹配：NCR 单号 / 缺陷名称 / 设备名称 / 批次 / SN / 检验项。</summary>
    public string? Keyword { get; init; }

    /// <summary>仅未关闭（Status != Closed）。</summary>
    public bool UnclosedOnly { get; init; }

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

    /// <summary>截断前的过程能力分组总数（界面据此提示"仅显示前 N 项 / 共 M 项"）。</summary>
    public int CapabilityTotal { get; init; }

    public List<QualityCountStatDto> DispositionStats { get; init; } = [];
    public List<QualityCountStatDto> TopDefects { get; init; } = [];
    public List<QualityCapabilityRowDto> Capabilities { get; init; } = [];
    public List<QualityTrendPointDto> Trend { get; init; } = [];
}

/// <summary>SPC 控制图查询请求：按设备 + 检验项在时间窗内收集全部测量值。</summary>
public sealed record QualitySpcChartRequest
{
    public string DeviceId { get; init; } = string.Empty;
    public string ItemName { get; init; } = string.Empty;
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
}

/// <summary>I 控制图数据点。</summary>
public sealed record QualitySpcPointDto
{
    public int Index { get; init; }
    public double Value { get; init; }
    public bool IsOutOfControl { get; init; }
}

/// <summary>SPC 判异点（Rule 为 <see cref="Kanban.Contracts.Metrics.SpcViolationRule"/> 整数值）。</summary>
public sealed record QualitySpcViolationDto
{
    public int Rule { get; init; }
    public int Index { get; init; }
}

/// <summary>
/// SPC I-MR 控制图结果（服务端按 <see cref="Kanban.Contracts.Metrics.SpcCalculator"/> 单源计算）。
/// 不存在匹配检验单/测量值返回 null；样本不足 2 个时仅给出中心线与单点。
/// </summary>
public sealed record QualitySpcChartResponse
{
    public string DeviceId { get; init; } = string.Empty;
    public string DeviceName { get; init; } = string.Empty;
    public string ItemName { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public double? LowerLimit { get; init; }
    public double? UpperLimit { get; init; }

    public int SampleCount { get; init; }
    public double CenterLine { get; init; }
    public double UpperControlLimit { get; init; }
    public double LowerControlLimit { get; init; }
    public double MovingRangeAverage { get; init; }
    public double MovingRangeUpperControlLimit { get; init; }

    /// <summary>按检验时间正序排列的原始测量值（用于绘制 I 图与移动极差图）。</summary>
    public List<double> Values { get; init; } = [];
    public List<QualitySpcPointDto> Points { get; init; } = [];
    public List<QualitySpcViolationDto> Violations { get; init; } = [];
}
