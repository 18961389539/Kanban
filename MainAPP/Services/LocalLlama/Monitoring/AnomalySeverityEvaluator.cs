namespace MainAPP.Services;

/// <summary>
/// 严重度评估：按规则类型与偏离幅度把已成立的异常映射到 低/中/高/严重。
/// 纯函数，不依赖 UI/LLM，便于单元测试。
/// </summary>
public sealed class AnomalySeverityEvaluator
{
    /// <summary>
    /// 按偏离幅度评估严重度。value 的含义随规则不同：
    /// 产量下降百分比、节拍增加百分比、OEE 下降百分点、报警次数、停机分钟数、
    /// 微停机相对基线的倍数、良率下降百分点、工单落后百分点、通信中断秒数、数据未更新秒数。
    /// </summary>
    public AnomalySeverity Evaluate(AnomalyRuleKind rule, double value) => rule switch
    {
        AnomalyRuleKind.ProductionDrop => value >= 45 ? AnomalySeverity.Critical : value >= 30 ? AnomalySeverity.High : AnomalySeverity.Medium,
        AnomalyRuleKind.CycleTimeIncrease => value >= 40 ? AnomalySeverity.Critical : value >= 25 ? AnomalySeverity.High : AnomalySeverity.Medium,
        AnomalyRuleKind.OeeDrop => value >= 30 ? AnomalySeverity.Critical : value >= 20 ? AnomalySeverity.High : AnomalySeverity.Medium,
        AnomalyRuleKind.AlarmFrequency => value >= 12 ? AnomalySeverity.Critical : value >= 8 ? AnomalySeverity.High : AnomalySeverity.Medium,
        AnomalyRuleKind.LongDowntime => value >= 40 ? AnomalySeverity.Critical : value >= 20 ? AnomalySeverity.High : AnomalySeverity.Medium,
        AnomalyRuleKind.MicroStops => value >= 5 ? AnomalySeverity.Critical : value >= 3 ? AnomalySeverity.High : AnomalySeverity.Medium,
        AnomalyRuleKind.YieldDrop => value >= 8 ? AnomalySeverity.Critical : value >= 5 ? AnomalySeverity.High : AnomalySeverity.Medium,
        AnomalyRuleKind.WorkOrderBehind => value >= 40 ? AnomalySeverity.Critical : value >= 25 ? AnomalySeverity.High : AnomalySeverity.Medium,
        AnomalyRuleKind.CommunicationLoss => value >= 900 ? AnomalySeverity.Critical : value >= 300 ? AnomalySeverity.High : AnomalySeverity.Medium,
        AnomalyRuleKind.DataFrozen => value >= 600 ? AnomalySeverity.Critical : value >= 180 ? AnomalySeverity.High : AnomalySeverity.Medium,
        _ => AnomalySeverity.Medium,
    };
}
