namespace Kanban.Collector.Core.Entities;

/// <summary>质量测量值：同一检验项可按样本序号记录多次测量（供 SPC 过程能力/控制图计算）。</summary>
public class QualityMeasurement
{
    public int Id { get; set; }
    public int InspectionId { get; set; }
    public int ItemId { get; set; }

    /// <summary>测量序号（从 0 开始，按录入顺序）。</summary>
    public int Seq { get; set; }

    public double Value { get; set; }
}
