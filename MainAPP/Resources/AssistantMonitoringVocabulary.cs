using System.Globalization;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// AI 主动异常监测的显示文案。
/// Services 目录受本地化守卫扫描，中文统一放在这里，业务代码只引用常量与方法。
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
    public const string SeverityLow = "低";
    public const string SeverityMedium = "中";
    public const string SeverityHigh = "高";
    public const string SeverityCritical = "严重";

    public static string SeverityName(AnomalySeverity severity) => severity switch
    {
        AnomalySeverity.Critical => SeverityCritical,
        AnomalySeverity.High => SeverityHigh,
        AnomalySeverity.Medium => SeverityMedium,
        _ => SeverityLow,
    };

    // ── 检测规则名称 ──
    public const string RuleProductionDrop = "产量异常";
    public const string RuleCycleTimeIncrease = "节拍异常";
    public const string RuleOeeDrop = "OEE 异常";
    public const string RuleAlarmFrequency = "报警频率异常";
    public const string RuleLongDowntime = "长时间停机";
    public const string RuleMicroStops = "微停机频繁";
    public const string RuleYieldDrop = "良率下降";
    public const string RuleWorkOrderBehind = "工单进度异常";
    public const string RuleCommunicationLoss = "通信异常";
    public const string RuleDataFrozen = "数据冻结";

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
    public const string BaselineUnavailable = "数据量不足，无法建立基线（已有 {0} 个历史样本，至少需要 {1} 个）。";
    public const string BaselineUnavailableShort = "无法建立基线";
    public const string BaselineNoticeTitle = "无法建立基线";

    // ── 设备状态名 ──
    public const string StateRunning = "运行";
    public const string StateAlarm = "报警";
    public const string StatePaused = "待机";
    public const string StateOffline = "离线";
    public const string StateUnknown = "未知";

    public static string StateName(int statusWord) => statusWord switch
    {
        0 => StateOffline,
        1 => StateRunning,
        2 => StateAlarm,
        3 => StatePaused,
        _ => StateUnknown,
    };

    // ── 标题与摘要模板 ──
    public const string TitleFormat = "{0} {1}";
    public const string SummaryProductionDrop = "最近{0}分钟实际产量{1}件，比历史同期基线{2}件下降{3:0.0}%。";
    public const string SummaryCycleTimeIncrease = "最近{0}分钟平均节拍{1:0.0}秒，比历史同期基线{2:0.0}秒增加{3:0.0}%。";
    public const string SummaryOeeDrop = "当前班次 OEE {0:0.0}%，比历史同班次基线{1:0.0}%下降{2:0.0}个百分点。";
    public const string SummaryAlarmFrequency = "最近{0}分钟内「{1}」重复触发{2}次。";
    public const string SummaryLongDowntime = "设备已连续{0}{1:0.0}分钟（自 {2} 起）。";
    public const string SummaryMicroStops = "最近{0}分钟微停机{1}次，历史基线{2:0.0}次（超过{3:0.0}倍）。";
    public const string SummaryYieldDrop = "当前班次良率{0:0.0}%（样本{1}件），比历史同班次基线{2:0.0}%下降{3:0.0}个百分点。";
    public const string SummaryWorkOrderBehind = "工单{0}计划进度{1:0.0}%，实际进度{2:0.0}%，落后{3:0.0}个百分点（已完成{4}/{5}件）。";
    public const string SummaryCommunicationLoss = "设备通信中断已持续{0}秒。";
    public const string SummaryDataFrozen = "设备数据已{0}秒未更新，超过预期更新周期。";

    // ── 证据/指标标签 ──
    public const string MetricActualProduction = "实际产量";
    public const string MetricBaselineProduction = "历史同期基线";
    public const string MetricCycleCurrent = "当前平均节拍";
    public const string MetricCycleBaseline = "历史同期节拍";
    public const string MetricOeeCurrent = "当前班次 OEE";
    public const string MetricOeeBaseline = "历史同班次 OEE";
    public const string MetricYieldCurrent = "当前良率";
    public const string MetricYieldBaseline = "历史同班次良率";
    public const string MetricAlarmCount = "重复触发次数";
    public const string MetricDowntimeMinutes = "持续停机时长";
    public const string MetricMicroStops = "微停机次数";
    public const string MetricMicroStopBaseline = "历史微停机基线";
    public const string MetricWorkOrderActual = "实际进度";
    public const string MetricWorkOrderPlanned = "计划进度";
    public const string MetricOfflineSeconds = "通信中断时长";
    public const string MetricDataAgeSeconds = "数据未更新时长";

    public const string UnitPieces = "件";
    public const string UnitSeconds = "秒";
    public const string UnitMinutes = "分钟";
    public const string UnitTimes = "次";
    public const string UnitPercent = "%";
    public const string UnitPercentagePoint = "个百分点";

    public const string EvidenceWindow = "统计窗口：{0} ~ {1}";
    public const string EvidenceBaselineSamples = "基线样本：{0} 个历史同期窗口";
    public const string EvidenceAlarmName = "报警：{0}";
    public const string EvidenceTopAlarm = "同期出现{0}次{1}报警";
    public const string EvidenceWorkOrder = "工单：{0}（{1}）";
    public const string EvidenceState = "当前状态：{0}";
    public const string EvidenceLastUpdate = "最近一次数据更新：{0}";

    // ── 兜底解释（大模型不可用或调用失败时使用）──
    public const string FallbackProductionDrop = "建议检查设备当前状态、节拍变化和近期报警记录，确认是否存在停机或换型影响。";
    public const string FallbackCycleTimeIncrease = "建议检查设备运行速度、来料状态和近期报警，确认是否存在降速运行或频繁等待。";
    public const string FallbackOeeDrop = "建议对比本班次与历史同班次的停机、报警和不良情况，优先处理占比最高的损失项。";
    public const string FallbackAlarmFrequency = "建议优先检查该报警对应的部位和动作过程，确认是否存在重复触发或复位不彻底。";
    public const string FallbackLongDowntime = "建议确认设备当前状态和报警信息，及时安排现场处理。";
    public const string FallbackMicroStops = "建议检查频繁短停对应的工位、传感器和来料情况。";
    public const string FallbackYieldDrop = "建议检查近期不良类型和工艺参数变化，确认是否为连续不良。";
    public const string FallbackWorkOrderBehind = "建议评估剩余产量与有效工作时间，必要时调整排产或安排加班。";
    public const string FallbackCommunicationLoss = "建议检查 PLC 网络连接、采集服务和设备通讯状态。";
    public const string FallbackDataFrozen = "建议检查采集服务、PLC 连接和数据写入状态。";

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
    public const string ExplainSystemPrompt = "你是工业设备异常分析助手。根据给定的异常事件与证据，用一两句简洁的中文解释可能原因并给出排查建议。只能引用已提供的数据，不要编造未提供的数值。";
    public const string ExplainUserTemplate = "设备：{0}\n异常类型：{1}\n摘要：{2}\n指标：{3}\n证据：{4}\n请给出原因解释和排查建议。";
    public const string ExplainSeparator = "；";
    public const string ExplainMetricFormat = "{0} {1}";

    // ── 提醒与追问 ──
    public const string ActionQuestionTemplate = "请分析{0}出现「{1}」的原因，并给出排查建议。";
    public const string BannerFormat = "{0} — {1}{2}";
    public const string BannerFormatNoExplanation = "{0} — {1}";

    public static string Format(string template, params object?[] args)
        => string.Format(CultureInfo.InvariantCulture, template, args);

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
            Format(ExplainMetricFormat,
                string.IsNullOrEmpty(metric.Name) ? "" : metric.Name,
                string.IsNullOrEmpty(metric.Unit)
                    ? metric.Observed.ToString("0.##", CultureInfo.InvariantCulture)
                    : metric.Observed.ToString("0.##", CultureInfo.InvariantCulture) + metric.Unit)));
}
