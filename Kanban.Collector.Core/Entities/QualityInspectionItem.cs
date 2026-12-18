using Kanban.Contracts.Enums;

namespace Kanban.Collector.Core.Entities;

/// <summary>质量检验项（特性）：规格上下限 + 判定结果。测量值在 <see cref="QualityMeasurement"/>。</summary>
public class QualityInspectionItem
{
    public int Id { get; set; }
    public int InspectionId { get; set; }

    /// <summary>项内排序（保持界面录入顺序）。</summary>
    public int SortOrder { get; set; }

    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;

    /// <summary>标称值（仅作展示参考，不参与判定）。</summary>
    public double? Nominal { get; set; }

    public double? LowerLimit { get; set; }
    public double? UpperLimit { get; set; }

    /// <summary>单项判定：有测量值且全部在规格限内为 Pass；任一超限为 Fail；无测量为 Pending。</summary>
    public QualityInspectionResult Result { get; set; } = QualityInspectionResult.Pending;

    public string? Remark { get; set; }

    public List<QualityMeasurement> Measurements { get; set; } = [];
}
