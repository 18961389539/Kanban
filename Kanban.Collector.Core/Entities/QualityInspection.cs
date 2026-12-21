using Kanban.Contracts.Enums;

namespace Kanban.Collector.Core.Entities;

/// <summary>
/// 质量检验单实体（持久化到独立数据库 quality.db）。
/// 覆盖 IQC/IPQC/FQC/OQC/首件检验；一张检验单含多个检验项，每个检验项含若干测量值。
/// Result 由服务端按规格限自动判定后落库（不信任客户端传入值）。
/// </summary>
public class QualityInspection
{
    public int Id { get; set; }

    /// <summary>检验单号（业务显示键；空时由服务端按 QI-yyyyMMdd-NNN 生成）。</summary>
    public string InspectionNo { get; set; } = string.Empty;

    public QualityInspectionType Type { get; set; } = QualityInspectionType.IPQC;

    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;

    /// <summary>关联生产工单 Id（可空，不强制外键——工单可能在另一个库）。</summary>
    public int? WorkOrderId { get; set; }

    public string ProductCode { get; set; } = string.Empty;
    public string? BatchNo { get; set; }
    public string? Sn { get; set; }

    /// <summary>抽样数量（未填时取各检验项测量次数的最大值）。</summary>
    public int SampleSize { get; set; }

    /// <summary>批量大小（抽样方案输入，可空）。</summary>
    public int? LotSize { get; set; }

    /// <summary>接收质量限 AQL（百分比，可空）。</summary>
    public double? Aql { get; set; }

    /// <summary>接收数 Ac（可空）。</summary>
    public int? AcceptanceNumber { get; set; }

    /// <summary>拒收数 Re（可空）。</summary>
    public int? RejectionNumber { get; set; }

    public QualityInspectionStatus Status { get; set; } = QualityInspectionStatus.Open;
    public QualityInspectionResult Result { get; set; } = QualityInspectionResult.Pending;

    public string Inspector { get; set; } = string.Empty;
    public string? Remark { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    public DateTime? ClosedAt { get; set; }

    public List<QualityInspectionItem> Items { get; set; } = [];
}
