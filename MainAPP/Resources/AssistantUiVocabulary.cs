using System.Globalization;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// P1-08 AI 助手界面改版的显示文案：五个功能区域、回答操作按钮、执行进度、
/// 主动发现卡片、故障诊断、分析报告与设备知识库。
/// Services / ViewModels 受本地化守卫扫描，中文统一放在这里，业务代码只引用常量与方法。
/// </summary>
public static class AssistantUiVocabulary
{
    // ── 页签 ──
    public const string TabChat = "智能问答";
    public const string TabDiscovery = "主动发现";
    public const string TabDiagnosis = "故障诊断";
    public const string TabReports = "分析报告";
    public const string TabKnowledge = "设备知识库";
    public const string PageTitle = "AI 助手";

    // ── 17.1 回答操作按钮 ──
    public const string ActionViewRawData = "查看原始数据";
    public const string ActionViewTrendChart = "查看趋势图";
    public const string ActionOpenAlarmCenter = "跳转报警页面";
    public const string ActionOpenDeviceDetail = "跳转设备详情";
    public const string ActionComparePreviousShift = "对比上一班次";
    public const string ActionExportReport = "导出分析报告";
    public const string ActionCreateFollowUpTask = "创建跟踪任务";
    public const string ActionMarkCorrect = "标记分析正确";
    public const string ActionMarkWrong = "标记分析错误";

    public static string ActionLabel(AssistantAnswerActionKind kind) => kind switch
    {
        AssistantAnswerActionKind.ViewRawData => ActionViewRawData,
        AssistantAnswerActionKind.ViewTrendChart => ActionViewTrendChart,
        AssistantAnswerActionKind.OpenAlarmCenter => ActionOpenAlarmCenter,
        AssistantAnswerActionKind.OpenDeviceDetail => ActionOpenDeviceDetail,
        AssistantAnswerActionKind.ComparePreviousShift => ActionComparePreviousShift,
        AssistantAnswerActionKind.ExportReport => ActionExportReport,
        AssistantAnswerActionKind.CreateFollowUpTask => ActionCreateFollowUpTask,
        AssistantAnswerActionKind.MarkCorrect => ActionMarkCorrect,
        AssistantAnswerActionKind.MarkWrong => ActionMarkWrong,
        _ => ActionViewRawData,
    };

    // ── 回答操作结果与详情面板 ──
    public const string DetailClose = "关闭";
    public const string RawDataTitle = "查看原始数据";
    public const string RawDataEmpty = "本次回答没有可展示的原始查询记录。";
    public const string TrendChartTitle = "趋势图";
    public const string TrendChartShown = "已生成趋势图。";
    public const string TrendChartEmpty = "当前回答没有可用于绘制趋势图的数据。";
    public const string ComparePreviousShiftQuestion = "请对比上一班次和当前班次的产量、合格率和报警时长。";
    public const string OpenAlarmCenterDone = "已跳转到报警页面。";
    public const string OpenDeviceDetailDone = "已跳转到设备详情。";
    public const string ExportAnalysisTitle = "AI 分析报告";
    public const string ExportSucceeded = "已导出分析报告：{0}";
    public const string ExportFailed = "导出分析报告失败：{0}";
    public const string MarkedCorrect = "已标记为分析正确。";
    public const string MarkedWrong = "已标记为分析错误。";
    public const string MarkedCorrectShort = "已标记正确";
    public const string MarkedWrongShort = "已标记错误";
    public const string TrackingTaskTitle = "跟踪：{0}";
    public const string TrackingTaskCreated = "已创建跟踪任务：{0}";
    public const string TrackingTaskUnavailable = "当前环境没有配置跟踪任务服务。";
    public const string TrackingTaskFailed = "创建跟踪任务失败：{0}";

    // ── 17.2 执行进度 ──
    public const string ProgressReadDevice = "已读取设备运行状态";
    public const string ProgressQueryProduction = "已查询生产数据";
    public const string ProgressQueryAlarms = "已查询报警记录";
    public const string ProgressDowntime = "已完成停机时间计算";
    public const string ProgressQuality = "已查询质量数据";
    public const string ProgressOrders = "已查询工单进度";
    public const string ProgressKnowledge = "已检索设备知识库";
    public const string ProgressWeb = "已联网检索";
    public const string ProgressSql = "已查询数据库";
    public const string ProgressChart = "已生成趋势图";
    public const string ProgressMemory = "已读取历史记忆";
    public const string ProgressDiagnosis = "已完成根因分析";
    public const string ProgressExecutedFormat = "已执行查询：{0}";
    public const string GeneratingAnswer = "正在生成回答";
    public const string GeneratedAnswer = "已生成回答";
    public const string GeneratingReport = "正在生成分析报告";
    public const string GeneratedReport = "已生成分析报告";
    public const string ProgressTitle = "分析执行过程";

    public static string ProgressExecuted(string tool) => string.Format(CultureInfo.InvariantCulture, ProgressExecutedFormat, tool);

    // ── 原始数据 / 导出格式 ──
    public const string RawHeaderFormat = "查询时间：{0:yyyy-MM-dd HH:mm:ss}";
    public const string RawToolLineFormat = "[{0}] {1}（{2}）";
    public const string RawArgsLineFormat = "参数：{0}";
    public const string RawResultLineFormat = "结果：{0}";
    public const string RawStatusOk = "成功";
    public const string RawStatusEmpty = "没有查到";
    public const string RawStatusFailed = "失败";
    public const string RawStatusDenied = "无权限";
    public const string RawStatusLimit = "已达上限";
    public const string RawStatusTimeout = "超时";
    public const string RawStatusDuplicate = "重复调用";
    public const string RawStatusOther = "已执行";

    public static string RawStatusName(string status) => status switch
    {
        "ok" => RawStatusOk,
        "empty" => RawStatusEmpty,
        "failed" => RawStatusFailed,
        "denied" => RawStatusDenied,
        "limit" => RawStatusLimit,
        "timeout" => RawStatusTimeout,
        "duplicate" => RawStatusDuplicate,
        _ => RawStatusOther,
    };

    // ── 17.3 主动发现 ──
    public const string DiscoveryTitle = "主动发现";
    public const string DiscoveryHint = "后台自动检测异常与改善机会，展开卡片查看分析证据和处理状态。";
    public const string DiscoveryRefresh = "刷新";
    public const string DiscoveryEmpty = "当前没有发现异常或改善机会。";
    public const string DiscoveryDisabled = "主动监测未启用，可在系统设置中开启。";
    public const string DiscoverySummaryFormat = "共 {0} 项，其中高 {1} 项、中 {2} 项、低 {3} 项、建议 {4} 项";
    public const string DiscoveryLastUpdatedFormat = "最近刷新：{0:HH:mm:ss}";
    public const string SeverityHigh = "高";
    public const string SeverityMedium = "中";
    public const string SeverityLow = "低";
    public const string SeveritySuggestion = "建议";

    public static string DiscoverySeverity(AssistantDiscoverySeverity severity) => severity switch
    {
        AssistantDiscoverySeverity.High => SeverityHigh,
        AssistantDiscoverySeverity.Medium => SeverityMedium,
        AssistantDiscoverySeverity.Low => SeverityLow,
        _ => SeveritySuggestion,
    };

    public const string DiscoveryStatusPending = "待处理";
    public const string DiscoveryStatusAnalyzed = "已分析";
    public const string DiscoveryStatusIgnored = "已忽略";
    public const string DiscoveryStatusTracked = "跟踪中";

    public static string DiscoveryStatus(AssistantDiscoveryStatus status) => status switch
    {
        AssistantDiscoveryStatus.Analyzed => DiscoveryStatusAnalyzed,
        AssistantDiscoveryStatus.Ignored => DiscoveryStatusIgnored,
        AssistantDiscoveryStatus.Tracked => DiscoveryStatusTracked,
        _ => DiscoveryStatusPending,
    };

    public const string DiscoveryLabelDevice = "设备";
    public const string DiscoveryLabelDuration = "持续时间";
    public const string DiscoveryLabelStatus = "处理状态";
    public const string DiscoveryLabelEvidence = "分析证据";
    public const string DiscoveryExpand = "展开证据";
    public const string DiscoveryCollapse = "收起证据";
    public const string DiscoveryAnalyze = "分析原因";
    public const string DiscoveryIgnore = "暂时忽略";
    public const string DiscoveryDurationEmpty = "—";
    public const string DiscoveryDurationMinutes = "{0} 分钟";
    public const string DiscoveryMetricFormat = "{0}：{1}{2}";
    public const string DiscoveryMetricBaselineFormat = "{0}：{1}{2}（基线 {3}{4}）";
    public const string DiscoverySuggestionTitle = "存在产能改善机会";
    public const string DiscoverySuggestionSummary = "当前 OEE {0:0.0}%，待机占比 {1:0.0}%，建议排查待机与微停机损失。";
    public const string DiscoverySuggestionAction = "请分析{0}的产能改善机会，并给出可执行的改善建议。";
    public const string DiscoveryAnalyzeQuestion = "请分析{0}出现「{1}」的原因，并给出排查建议。";
    public const string DiscoveryActionDone = "已转入智能问答分析。";

    public static string FormatDiscoverySummary(int total, int high, int medium, int low, int suggestion)
        => string.Format(CultureInfo.InvariantCulture, DiscoverySummaryFormat, total, high, medium, low, suggestion);

    public static string FormatDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            return DiscoveryDurationEmpty;
        var minutes = Math.Max(1, (int)Math.Ceiling(duration.TotalMinutes));
        return string.Format(CultureInfo.InvariantCulture, DiscoveryDurationMinutes, minutes);
    }

    public static string FormatMetric(DiscoveryMetricView metric)
    {
        var observed = metric.Observed.ToString("0.##", CultureInfo.InvariantCulture);
        if (metric.Baseline is { } baseline)
        {
            var baseText = baseline.ToString("0.##", CultureInfo.InvariantCulture);
            return string.Format(CultureInfo.InvariantCulture, DiscoveryMetricBaselineFormat,
                metric.Name, observed, metric.Unit, baseText, metric.Unit);
        }

        return string.Format(CultureInfo.InvariantCulture, DiscoveryMetricFormat, metric.Name, observed, metric.Unit);
    }

    // ── 故障诊断页 ──
    public const string DiagnosisTitle = "故障诊断";
    public const string DiagnosisHint = "把连续报警归组为事件，识别首发报警，结合历史共现、条件概率、相似序列与维修反馈给出带证据的根因分析。";
    public const string DiagnosisDeviceLabel = "设备";
    public const string DiagnosisPeriodLabel = "时间范围";
    public const string DiagnosisRun = "开始诊断";
    public const string DiagnosisEmpty = "选择设备和时间范围后开始诊断，查看报警时间轴与根因分析。";
    public const string DiagnosisLoading = "正在分析报警事件…";
    public const string DiagnosisAllDevices = "全部设备";
    public const string DiagnosisPeriodToday = "今天";
    public const string DiagnosisPeriodYesterday = "昨天";
    public const string DiagnosisPeriodCurrentShift = "当前班次";
    public const string DiagnosisPeriodLast24 = "最近 24 小时";
    public const string DiagnosisPeriodTodayQuery = "今天";
    public const string DiagnosisPeriodYesterdayQuery = "昨天";
    public const string DiagnosisPeriodCurrentShiftQuery = "当前班次";
    public const string DiagnosisTimelineTitle = "报警时间轴";
    public const string DiagnosisCausesTitle = "根因分析";
    public const string DiagnosisNoTimeline = "没有报警时间轴记录。";
    public const string DiagnosisFirstOut = "首发报警";
    public const string DiagnosisAlarmCountFormat = "共 {0} 条报警";
    public const string DiagnosisConfidenceFormat = "置信度 {0:0}%";
    public const string DiagnosisEvidenceTitle = "证据";
    public const string DiagnosisChecksTitle = "建议排查";
    public const string DiagnosisSourceLabel = "来源";
    public const string DiagnosisSourceFeedback = "维修反馈";
    public const string DiagnosisSourceStatistics = "历史统计";
    public const string DiagnosisGeneratedAtFormat = "分析时间：{0:yyyy-MM-dd HH:mm:ss}";
    public const string DiagnosisNoAlarmText = "所选范围没有报警";
    public const string DiagnosisExportTitle = "导出诊断报告";
    public const string DiagnosisExportSucceeded = "已导出诊断报告：{0}";
    public const string DiagnosisExportFailed = "导出诊断报告失败：{0}";
    public const string DiagnosisUnavailable = "当前环境没有配置根因分析服务。";
    public const string DiagnosisFailed = "诊断失败：{0}";
    public const string DiagnosisTimeLineFormat = "时间：{0}";

    public static string DiagnosisPeriodName(int index) => index switch
    {
        1 => DiagnosisPeriodYesterday,
        2 => DiagnosisPeriodCurrentShift,
        3 => DiagnosisPeriodLast24,
        _ => DiagnosisPeriodToday,
    };

    public static string DiagnosisPeriodQuery(int index) => index switch
    {
        1 => DiagnosisPeriodYesterdayQuery,
        2 => DiagnosisPeriodCurrentShiftQuery,
        3 => "",
        _ => DiagnosisPeriodTodayQuery,
    };

    public static string DiagnosisSource(string? source) => source switch
    {
        "feedback" => DiagnosisSourceFeedback,
        "statistics" => DiagnosisSourceStatistics,
        _ => string.IsNullOrWhiteSpace(source) ? DiagnosisSourceStatistics : source!,
    };

    // ── 分析报告页 ──
    public const string ReportsTitle = "分析报告";
    public const string ReportsHint = "按设备生成日报、周报与交接班报告，可导出为 Markdown 文件并保留历史记录。";
    public const string ReportKindLabel = "报告类型";
    public const string ReportDeviceLabel = "设备";
    public const string ReportDaily = "日报";
    public const string ReportWeekly = "周报";
    public const string ReportHandover = "交接班报告";
    public const string ReportGenerate = "生成报告";
    public const string ReportExport = "导出报告";
    public const string ReportEmpty = "选择报告类型后生成日报、周报或交接班报告。";
    public const string ReportGenerating = "正在生成报告…";
    public const string ReportUnavailable = "当前环境没有配置报告生成服务。";
    public const string ReportFailed = "生成报告失败：{0}";
    public const string ReportExportSucceeded = "已导出报告：{0}";
    public const string ReportExportFailed = "导出报告失败：{0}";
    public const string ReportSavedTitle = "历史报告";
    public const string ReportSavedEmpty = "还没有生成或导出的报告记录。";
    public const string ReportSavedCountFormat = "共 {0} 份";
    public const string ReportSavedItemFormat = "{0} · {1}";
    public const string ReportSavedAtFormat = "生成于 {0:yyyy-MM-dd HH:mm}";
    public const string ReportAllDevices = "全部设备";
    public const string ReportPeriodDaily = "昨天";
    public const string ReportPeriodWeekly = "本周";
    public const string ReportPeriodHandover = "当前班次";
    public const string ReportTitleDaily = "生产日报（{0:yyyy-MM-dd}）";
    public const string ReportTitleWeekly = "生产周报（{0:MM-dd} 至 {1:MM-dd}）";
    public const string ReportTitleHandover = "交接班报告（{0:yyyy-MM-dd HH:mm}）";
    public const string ReportHeaderGeneratedAt = "生成时间：{0:yyyy-MM-dd HH:mm:ss}";
    public const string ReportHeaderDevice = "设备范围：{0}";
    public const string ReportHeaderPeriod = "统计口径：{0}";
    public const string ReportSectionOutput = "一、产量与质量";
    public const string ReportSectionOee = "二、OEE 与停机";
    public const string ReportSectionAlarms = "三、报警记录";
    public const string ReportSectionOrders = "四、工单进度";
    public const string ReportSectionAnomalies = "五、主动发现异常";
    public const string ReportSectionOutputQuestion = "{0}的产量";
    public const string ReportSectionUnavailable = "本节数据暂不可用。";
    public const string ReportAnomaliesEmpty = "本时段没有主动发现异常记录。";
    public const string ReportAnomalyLineFormat = "- {0}｜{1}｜{2}";
    public const string ReportFooter = "本报告由系统按查询时间自动生成；历史数据有统计口径，实时状态请以页面最新数据为准。";
    public const string ReportContentUnavailable = "报告生成服务未返回内容。";

    public static string ReportKindName(AssistantReportKind kind) => kind switch
    {
        AssistantReportKind.Weekly => ReportWeekly,
        AssistantReportKind.Handover => ReportHandover,
        _ => ReportDaily,
    };

    // ── 设备知识库页 ──
    public const string KnowledgeTitle = "设备知识库";
    public const string KnowledgeHint = "集中管理技术资料与维修经验，支持关键词检索并标注文件名称、页码或章节出处。";
    public const string KnowledgeSearch = "检索";
    public const string KnowledgeRefresh = "刷新";
    public const string KnowledgeSearchPlaceholder = "输入关键词检索技术资料、报警代码、维修经验…";
    public const string KnowledgeDocsTitle = "技术资料与维修经验";
    public const string KnowledgeHitsTitle = "检索结果";
    public const string KnowledgeEmpty = "知识库还没有导入资料。可在智能问答中要求导入 PDF、DOCX、XLSX、TXT、MD 文件。";
    public const string KnowledgeHitsEmpty = "没有检索到匹配内容。";
    public const string KnowledgeSearchPrompt = "输入关键词开始检索，结果会标注文件与页码/章节。";
    public const string KnowledgeDocCountFormat = "共 {0} 份资料";
    public const string KnowledgeDocMetaFormat = "{0} · {1} 页 · {2} 个片段 · 导入于 {3:yyyy-MM-dd}";
    public const string KnowledgeDocMetaNoPagesFormat = "{0} · {1} 个片段 · 导入于 {2:yyyy-MM-dd}";
    public const string KnowledgeHitPageFormat = "第 {0} 页";
    public const string KnowledgeHitSectionFormat = "章节：{0}";
    public const string KnowledgeHitMetaFormat = "{0} · {1}";
    public const string KnowledgeLoadFailed = "读取知识库失败：{0}";
    public const string KnowledgeSearchFailed = "检索知识库失败：{0}";
    public const string KnowledgeUnavailable = "当前环境没有配置设备知识库服务。";
    public const string KnowledgeQueryTooLong = "检索关键词不能超过 {0} 个字符。";

    // ── 分析执行过程 / 操作反馈 ──
    public const string ActionFeedbackClose = "关闭提示";
    public const string DetailPanelTitle = "详情";
}

/// <summary>主动发现卡片的处理状态。</summary>
public enum AssistantDiscoveryStatus
{
    Pending = 0,
    Analyzed = 1,
    Ignored = 2,
    Tracked = 3,
}

/// <summary>主动发现卡片上一项指标的展示视图。</summary>
public readonly record struct DiscoveryMetricView(string Name, double Observed, double? Baseline, string Unit);
