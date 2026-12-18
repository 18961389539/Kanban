using Kanban.Contracts.Enums;

namespace Kanban.Collector.Core.Services;

/// <summary>
/// 质量检验判定规则（单源）：单项判定与整单判定，服务端落库前重算，不信任客户端传入结果。
/// </summary>
public static class QualityEvaluation
{
    /// <summary>
    /// 单项判定：无有限测量值 → Pending；任一测量值超出规格限（含等于边界视为合格，严格小于/大于才超差）→ Fail；
    /// 否则 Pass。无规格限时只要有测量值即 Pass。
    /// </summary>
    public static QualityInspectionResult EvaluateItem(
        IReadOnlyList<double> measurements,
        double? lowerLimit,
        double? upperLimit)
    {
        var hasMeasurement = false;
        foreach (var value in measurements)
        {
            if (!double.IsFinite(value)) continue;
            hasMeasurement = true;
            if ((lowerLimit.HasValue && value < lowerLimit.Value)
                || (upperLimit.HasValue && value > upperLimit.Value))
                return QualityInspectionResult.Fail;
        }
        return hasMeasurement ? QualityInspectionResult.Pass : QualityInspectionResult.Pending;
    }

    /// <summary>整单判定：任一检验项 Fail → Fail；全部 Pass（且至少一项）→ Pass；否则 Pending。</summary>
    public static QualityInspectionResult EvaluateInspection(IReadOnlyList<QualityInspectionResult> itemResults)
    {
        if (itemResults.Count == 0)
            return QualityInspectionResult.Pending;
        var allPass = true;
        foreach (var result in itemResults)
        {
            if (result == QualityInspectionResult.Fail)
                return QualityInspectionResult.Fail;
            if (result != QualityInspectionResult.Pass)
                allPass = false;
        }
        return allPass ? QualityInspectionResult.Pass : QualityInspectionResult.Pending;
    }
}
