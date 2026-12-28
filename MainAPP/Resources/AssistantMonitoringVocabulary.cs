using System.Globalization;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// AI 主动异常监测的显示文案。
/// 所有会直接展示给用户的文案均在 Localization.csv 中维护四语言译文，
/// 本类只提供强类型访问入口与格式化逻辑。
/// </summary>
public static class AssistantMonitoringVocabulary
{
    // ── 操作按钮 ──
    public static string ViewAction => Strings.AssistantMon_ViewAction;
    public static string AnalyzeAction => Strings.AssistantMon_AnalyzeAction;
    public static string IgnoreAction => Strings.AssistantMon_IgnoreAction;

    // ── 设置项 ──
    public static string EnableLabel => Strings.AssistantMon_EnableLabel;
    public static string EnableTooltip => Strings.AssistantMon_EnableTooltip;

    // ── 严重度 ──
    public static string SeverityLow => Strings.AssistantMon_SeverityLow;
    public static string SeverityMedium => Strings.AssistantMon_SeverityMedium;
    public static string SeverityHigh => Strings.AssistantMon_SeverityHigh;
    public static string SeverityCritical => Strings.AssistantMon_SeverityCritical;

    public static string SeverityName(AnomalySeverity severity) => severity switch
    {
        AnomalySeverity.Critical => SeverityCritical,
        AnomalySeverity.High => SeverityHigh,
        AnomalySeverity.Medium => SeverityMedium,
        _ => SeverityLow,
    };

    // ── 检测规则名称 ──
    public static string RuleProductionDrop => Strings.AssistantMon_RuleProductionDrop;
    public static string RuleCycleTimeIncrease => Strings.AssistantMon_RuleCycleTimeIncrease;
    public static string RuleOeeDrop => Strings.AssistantMon_RuleOeeDrop;
    public static string RuleAlarmFrequency => Strings.AssistantMon_RuleAlarmFrequency;
    public static string RuleLongDowntime => Strings.AssistantMon_RuleLongDowntime;
    public static string RuleMicroStops => Strings.AssistantMon_RuleMicroStops;
    public static string RuleYieldDrop => Strings.AssistantMon_RuleYieldDrop;
    public static string RuleWorkOrderBehind => Strings.AssistantMon_RuleWorkOrderBehind;
    public static string RuleCommunicationLoss => Strings.AssistantMon_RuleCommunicationLoss;
    public static string RuleDataFrozen => Strings.AssistantMon_RuleDataFrozen;

    public static string RuleName(AnomalyRuleKind rule) => rule switch
    {
        AnomalyRuleKind.ProductionDrop => RuleProductionDrop,
        AnomalyRuleKind.CycleTimeIncrease => RuleCycleTimeIncrease,
        AnomalyRuleKind.OeeDrop => RuleOeeDrop,
        AnomalyRuleKind.AlarmFrequency => RuleAlarmFrequency,
        AnomalyRuleKind.LongDowntime => RuleLongDowntime,
        AnomalyRuleKind.MicroStops => RuleMicroStops,
        AnomalyRuleKind.YieldDrop => RuleYieldDrop,
        AnomalyRuleKind.WorkOrderBehind => RuleWorkOrderBehind,
        AnomalyRuleKind.CommunicationLoss => RuleCommunicationLoss,
        AnomalyRuleKind.DataFrozen => RuleDataFrozen,
        _ => RuleProductionDrop,
    };

    // ── 基线状态 ──
    public static string BaselineUnavailable => Strings.AssistantMon_BaselineUnavailable;
    public static string BaselineUnavailableShort => Strings.AssistantMon_BaselineUnavailableShort;
    public static string BaselineNoticeTitle => Strings.AssistantMon_BaselineNoticeTitle;

    // ── 设备状态名 ──
    public static string StateRunning => Strings.AssistantMon_StateRunning;
    public static string StateAlarm => Strings.AssistantMon_StateAlarm;
    public static string StatePaused => Strings.AssistantMon_StatePaused;
    public static string StateOffline => Strings.AssistantMon_StateOffline;
    public static string StateUnknown => Strings.AssistantMon_StateUnknown;

    public static string StateName(int statusWord) => statusWord switch
    {
        0 => StateOffline,
        1 => StateRunning,
        2 => StateAlarm,
        3 => StatePaused,
        _ => StateUnknown,
    };

    // ── 标题与摘要模板 ──
    public static string TitleFormat => Strings.AssistantMon_TitleFormat;
    public static string SummaryProductionDrop => Strings.AssistantMon_SummaryProductionDrop;
    public static string SummaryCycleTimeIncrease => Strings.AssistantMon_SummaryCycleTimeIncrease;
    public static string SummaryOeeDrop => Strings.AssistantMon_SummaryOeeDrop;
    public static string SummaryAlarmFrequency => Strings.AssistantMon_SummaryAlarmFrequency;
    public static string SummaryLongDowntime => Strings.AssistantMon_SummaryLongDowntime;
    public static string SummaryMicroStops => Strings.AssistantMon_SummaryMicroStops;
    public static string SummaryYieldDrop => Strings.AssistantMon_SummaryYieldDrop;
    public static string SummaryWorkOrderBehind => Strings.AssistantMon_SummaryWorkOrderBehind;
    public static string SummaryCommunicationLoss => Strings.AssistantMon_SummaryCommunicationLoss;
    public static string SummaryDataFrozen => Strings.AssistantMon_SummaryDataFrozen;

    // ── 证据/指标标签 ──
    public static string MetricActualProduction => Strings.AssistantMon_MetricActualProduction;
    public static string MetricBaselineProduction => Strings.AssistantMon_MetricBaselineProduction;
    public static string MetricCycleCurrent => Strings.AssistantMon_MetricCycleCurrent;
    public static string MetricCycleBaseline => Strings.AssistantMon_MetricCycleBaseline;
    public static string MetricOeeCurrent => Strings.AssistantMon_MetricOeeCurrent;
    public static string MetricOeeBaseline => Strings.AssistantMon_MetricOeeBaseline;
    public static string MetricYieldCurrent => Strings.AssistantMon_MetricYieldCurrent;
    public static string MetricYieldBaseline => Strings.AssistantMon_MetricYieldBaseline;
    public static string MetricAlarmCount => Strings.AssistantMon_MetricAlarmCount;
    public static string MetricDowntimeMinutes => Strings.AssistantMon_MetricDowntimeMinutes;
    public static string MetricMicroStops => Strings.AssistantMon_MetricMicroStops;
    public static string MetricMicroStopBaseline => Strings.AssistantMon_MetricMicroStopBaseline;
    public static string MetricWorkOrderActual => Strings.AssistantMon_MetricWorkOrderActual;
    public static string MetricWorkOrderPlanned => Strings.AssistantMon_MetricWorkOrderPlanned;
    public static string MetricOfflineSeconds => Strings.AssistantMon_MetricOfflineSeconds;
    public static string MetricDataAgeSeconds => Strings.AssistantMon_MetricDataAgeSeconds;

    public static string UnitPieces => Strings.AssistantMon_UnitPieces;
    public static string UnitSeconds => Strings.AssistantMon_UnitSeconds;
    public static string UnitMinutes => Strings.AssistantMon_UnitMinutes;
    public static string UnitTimes => Strings.AssistantMon_UnitTimes;
    public static string UnitPercent => Strings.AssistantMon_UnitPercent;
    public static string UnitPercentagePoint => Strings.AssistantMon_UnitPercentagePoint;

    public static string EvidenceWindow => Strings.AssistantMon_EvidenceWindow;
    public static string EvidenceBaselineSamples => Strings.AssistantMon_EvidenceBaselineSamples;
    public static string EvidenceAlarmName => Strings.AssistantMon_EvidenceAlarmName;
    public static string EvidenceTopAlarm => Strings.AssistantMon_EvidenceTopAlarm;
    public static string EvidenceWorkOrder => Strings.AssistantMon_EvidenceWorkOrder;
    public static string EvidenceState => Strings.AssistantMon_EvidenceState;
    public static string EvidenceLastUpdate => Strings.AssistantMon_EvidenceLastUpdate;

    // ── 兜底解释（大模型不可用或调用失败时使用）──
    public static string FallbackProductionDrop => Strings.AssistantMon_FallbackProductionDrop;
    public static string FallbackCycleTimeIncrease => Strings.AssistantMon_FallbackCycleTimeIncrease;
    public static string FallbackOeeDrop => Strings.AssistantMon_FallbackOeeDrop;
    public static string FallbackAlarmFrequency => Strings.AssistantMon_FallbackAlarmFrequency;
    public static string FallbackLongDowntime => Strings.AssistantMon_FallbackLongDowntime;
    public static string FallbackMicroStops => Strings.AssistantMon_FallbackMicroStops;
    public static string FallbackYieldDrop => Strings.AssistantMon_FallbackYieldDrop;
    public static string FallbackWorkOrderBehind => Strings.AssistantMon_FallbackWorkOrderBehind;
    public static string FallbackCommunicationLoss => Strings.AssistantMon_FallbackCommunicationLoss;
    public static string FallbackDataFrozen => Strings.AssistantMon_FallbackDataFrozen;

    public static string FallbackExplanation(AnomalyRuleKind rule) => rule switch
    {
        AnomalyRuleKind.ProductionDrop => FallbackProductionDrop,
        AnomalyRuleKind.CycleTimeIncrease => FallbackCycleTimeIncrease,
        AnomalyRuleKind.OeeDrop => FallbackOeeDrop,
        AnomalyRuleKind.AlarmFrequency => FallbackAlarmFrequency,
        AnomalyRuleKind.LongDowntime => FallbackLongDowntime,
        AnomalyRuleKind.MicroStops => FallbackMicroStops,
        AnomalyRuleKind.YieldDrop => FallbackYieldDrop,
        AnomalyRuleKind.WorkOrderBehind => FallbackWorkOrderBehind,
        AnomalyRuleKind.CommunicationLoss => FallbackCommunicationLoss,
        AnomalyRuleKind.DataFrozen => FallbackDataFrozen,
        _ => FallbackProductionDrop,
    };

    // ── 大模型解释提示词 ──
    public static string ExplainSystemPrompt => Strings.AssistantMon_ExplainSystemPrompt;
    public static string ExplainUserTemplate => Strings.AssistantMon_ExplainUserTemplate;
    public static string ExplainSeparator => Strings.AssistantMon_ExplainSeparator;
    public const string ExplainMetricFormat = "{0} {1}";

    // ── 提醒与追问 ──
    public static string ActionQuestionTemplate => Strings.AssistantMon_ActionQuestionTemplate;
    public static string BannerFormat => Strings.AssistantMon_BannerFormat;
    public static string BannerFormatNoExplanation => Strings.AssistantMon_BannerFormatNoExplanation;

    public static string Format(string template, params object?[] args)
        => string.Format(CultureInfo.CurrentCulture, template, args);

    public static string FormatSummary(AnomalyEvent evt)
        => string.IsNullOrEmpty(evt.Summary)
            ? Format(TitleFormat, evt.DeviceName, RuleName(evt.Rule))
            : evt.Summary;

    /// <summary>解析横幅标题：事件自带 Title 优先，否则用「设备名 + 规则名」。</summary>
    public static string ResolveTitle(AnomalyEvent evt)
        => string.IsNullOrEmpty(evt.Title)
            ? Format(TitleFormat, evt.DeviceName, RuleName(evt.Rule))
            : evt.Title;

    public static string FormatAlertBanner(AnomalyEvent evt)
    {
        var title = ResolveTitle(evt);
        var summary = FormatSummary(evt);
        return string.IsNullOrEmpty(evt.Explanation)
            ? Format(BannerFormatNoExplanation, title, summary)
            : Format(BannerFormat, title, summary, evt.Explanation);
    }

    public static string FormatNotification(AnomalyEvent evt) => FormatAlertBanner(evt);

    public static string FormatBaselineNotice(int samples, int required)
        => Format(BaselineUnavailable, samples, required);

    public static string FormatMetrics(AnomalyEvent evt)
        => string.Join(ExplainSeparator, evt.Metrics.Select(metric =>
        {
            var value = metric.Observed.ToString("0.##", CultureInfo.InvariantCulture);
            var withUnit = string.IsNullOrEmpty(metric.Unit)
                ? value
                : metric.Unit == "%" ? value + metric.Unit : value + " " + metric.Unit;
            return Format(ExplainMetricFormat,
                string.IsNullOrEmpty(metric.Name) ? "" : metric.Name,
                withUnit);
        }));
}
