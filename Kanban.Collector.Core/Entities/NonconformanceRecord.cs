using Kanban.Contracts.Enums;

namespace Kanban.Collector.Core.Entities;

/// <summary>
/// 不良处置单（NCR）：不合格品的隔离、原因分析与处置闭环（返工/报废/让步接收/退货）。
/// 可关联检验单/检验项，也可独立创建（巡检、客户投诉等来源）。
/// </summary>
public class NonconformanceRecord
{
    public int Id { get; set; }

    /// <summary>处置单号（空时由服务端按 NCR-yyyyMMdd-NNN 生成）。</summary>
    public string NcrNo { get; set; } = string.Empty;

    public int? InspectionId { get; set; }
    public string? ItemName { get; set; }

    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public string? Sn { get; set; }
    public string? BatchNo { get; set; }
    public string? ProductCode { get; set; }

    public string DefectName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public NonconformanceSeverity Severity { get; set; } = NonconformanceSeverity.Minor;
    public int Qty { get; set; } = 1;
    public NonconformanceDisposition Disposition { get; set; } = NonconformanceDisposition.Pending;
    public NonconformanceStatus Status { get; set; } = NonconformanceStatus.Open;

    public string? Owner { get; set; }
    public string? RootCause { get; set; }
    public string? Action { get; set; }
    public string? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    public DateTime? ClosedAt { get; set; }
}
