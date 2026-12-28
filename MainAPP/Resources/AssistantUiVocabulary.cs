using System.Globalization;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// P1-08 AI 助手界面改版的显示文案：五个功能区域、回答操作按钮、执行进度、
/// 主动发现卡片、故障诊断、分析报告与设备知识库。
/// 所有界面文案均在 Localization.csv 中维护四语言译文，本类只提供强类型访问入口。
/// </summary>
public static class AssistantUiVocabulary
{
    // ── 页签 ──
    public static string TabChat => Strings.AssistantUi_TabChat;
    public static string TabDiscovery => Strings.AssistantUi_TabDiscovery;
    public static string TabDiagnosis => Strings.AssistantUi_TabDiagnosis;
    public static string TabReports => Strings.AssistantUi_TabReports;
    public static string TabKnowledge => Strings.AssistantUi_TabKnowledge;
    public static string PageTitle => Strings.AssistantUi_PageTitle;

    // ── 17.1 回答操作按钮 ──
    public static string ActionViewRawData => Strings.AssistantUi_ActionViewRawData;
    public static string ActionViewTrendChart => Strings.AssistantUi_ActionViewTrendChart;
    public static string ActionOpenAlarmCenter => Strings.AssistantUi_ActionOpenAlarmCenter;
    public static string ActionOpenDeviceDetail => Strings.AssistantUi_ActionOpenDeviceDetail;
    public static string ActionComparePreviousShift => Strings.AssistantUi_ActionComparePreviousShift;
    public static string ActionExportReport => Strings.AssistantUi_ActionExportReport;
    public static string ActionCreateFollowUpTask => Strings.AssistantUi_ActionCreateFollowUpTask;
    public static string ActionMarkCorrect => Strings.AssistantUi_ActionMarkCorrect;
    public static string ActionMarkWrong => Strings.AssistantUi_ActionMarkWrong;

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
    public static string DetailClose => Strings.AssistantUi_DetailClose;
    public static string RawDataTitle => Strings.AssistantUi_RawDataTitle;
    public static string RawDataEmpty => Strings.AssistantUi_RawDataEmpty;
    public static string TrendChartTitle => Strings.AssistantUi_TrendChartTitle;
    public static string TrendChartShown => Strings.AssistantUi_TrendChartShown;
    public static string TrendChartEmpty => Strings.AssistantUi_TrendChartEmpty;
    public static string ComparePreviousShiftQuestion => Strings.AssistantUi_ComparePreviousShiftQuestion;
    public static string OpenAlarmCenterDone => Strings.AssistantUi_OpenAlarmCenterDone;
    public static string OpenDeviceDetailDone => Strings.AssistantUi_OpenDeviceDetailDone;
    public static string ExportAnalysisTitle => Strings.AssistantUi_ExportAnalysisTitle;
    public static string ExportSucceeded => Strings.AssistantUi_ExportSucceeded;
    public static string ExportFailed => Strings.AssistantUi_ExportFailed;
    public static string MarkedCorrect => Strings.AssistantUi_MarkedCorrect;
    public static string MarkedWrong => Strings.AssistantUi_MarkedWrong;
    public static string MarkedCorrectShort => Strings.AssistantUi_MarkedCorrectShort;
    public static string MarkedWrongShort => Strings.AssistantUi_MarkedWrongShort;
    public static string TrackingTaskTitle => Strings.AssistantUi_TrackingTaskTitle;
    public static string TrackingTaskCreated => Strings.AssistantUi_TrackingTaskCreated;
    public static string TrackingTaskUnavailable => Strings.AssistantUi_TrackingTaskUnavailable;
    public static string TrackingTaskFailed => Strings.AssistantUi_TrackingTaskFailed;

    // ── 17.2 执行进度 ──
    public static string ProgressReadDevice => Strings.AssistantUi_ProgressReadDevice;
    public static string ProgressQueryProduction => Strings.AssistantUi_ProgressQueryProduction;
    public static string ProgressQueryAlarms => Strings.AssistantUi_ProgressQueryAlarms;
    public static string ProgressDowntime => Strings.AssistantUi_ProgressDowntime;
    public static string ProgressQuality => Strings.AssistantUi_ProgressQuality;
    public static string ProgressOrders => Strings.AssistantUi_ProgressOrders;
    public static string ProgressKnowledge => Strings.AssistantUi_ProgressKnowledge;
    public static string ProgressWeb => Strings.AssistantUi_ProgressWeb;
    public static string ProgressSql => Strings.AssistantUi_ProgressSql;
    public static string ProgressChart => Strings.AssistantUi_ProgressChart;
    public static string ProgressMemory => Strings.AssistantUi_ProgressMemory;
    public static string ProgressDiagnosis => Strings.AssistantUi_ProgressDiagnosis;
    public static string ProgressExecutedFormat => Strings.AssistantUi_ProgressExecutedFormat;
    public static string GeneratingAnswer => Strings.AssistantUi_GeneratingAnswer;
    public static string GeneratedAnswer => Strings.AssistantUi_GeneratedAnswer;
    public static string GeneratingReport => Strings.AssistantUi_GeneratingReport;
    public static string GeneratedReport => Strings.AssistantUi_GeneratedReport;
    public static string ProgressTitle => Strings.AssistantUi_ProgressTitle;

    public static string ProgressExecuted(string tool) => string.Format(CultureInfo.InvariantCulture, ProgressExecutedFormat, tool);

    // ── 原始数据 / 导出格式 ──
    public static string RawHeaderFormat => Strings.AssistantUi_RawHeaderFormat;
    public static string RawToolLineFormat => Strings.AssistantUi_RawToolLineFormat;
    public static string RawArgsLineFormat => Strings.AssistantUi_RawArgsLineFormat;
    public static string RawResultLineFormat => Strings.AssistantUi_RawResultLineFormat;
    public static string RawStatusOk => Strings.AssistantUi_RawStatusOk;
    public static string RawStatusEmpty => Strings.AssistantUi_RawStatusEmpty;
    public static string RawStatusFailed => Strings.AssistantUi_RawStatusFailed;
    public static string RawStatusDenied => Strings.AssistantUi_RawStatusDenied;
    public static string RawStatusLimit => Strings.AssistantUi_RawStatusLimit;
    public static string RawStatusTimeout => Strings.AssistantUi_RawStatusTimeout;
    public static string RawStatusDuplicate => Strings.AssistantUi_RawStatusDuplicate;
    public static string RawStatusOther => Strings.AssistantUi_RawStatusOther;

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
    public static string DiscoveryTitle => Strings.AssistantUi_DiscoveryTitle;
    public static string DiscoveryHint => Strings.AssistantUi_DiscoveryHint;
    public static string DiscoveryRefresh => Strings.AssistantUi_DiscoveryRefresh;
    public static string DiscoveryEmpty => Strings.AssistantUi_DiscoveryEmpty;
    public static string DiscoveryDisabled => Strings.AssistantUi_DiscoveryDisabled;
    public static string DiscoverySummaryFormat => Strings.AssistantUi_DiscoverySummaryFormat;
    public static string DiscoveryLastUpdatedFormat => Strings.AssistantUi_DiscoveryLastUpdatedFormat;
    public static string SeverityHigh => Strings.AssistantUi_SeverityHigh;
    public static string SeverityMedium => Strings.AssistantUi_SeverityMedium;
    public static string SeverityLow => Strings.AssistantUi_SeverityLow;
    public static string SeveritySuggestion => Strings.AssistantUi_SeveritySuggestion;

    public static string DiscoverySeverity(AssistantDiscoverySeverity severity) => severity switch
    {
        AssistantDiscoverySeverity.High => SeverityHigh,
        AssistantDiscoverySeverity.Medium => SeverityMedium,
        AssistantDiscoverySeverity.Low => SeverityLow,
        _ => SeveritySuggestion,
    };

    public static string DiscoveryStatusPending => Strings.AssistantUi_DiscoveryStatusPending;
    public static string DiscoveryStatusAnalyzed => Strings.AssistantUi_DiscoveryStatusAnalyzed;
    public static string DiscoveryStatusIgnored => Strings.AssistantUi_DiscoveryStatusIgnored;
    public static string DiscoveryStatusTracked => Strings.AssistantUi_DiscoveryStatusTracked;

    public static string DiscoveryStatus(AssistantDiscoveryStatus status) => status switch
    {
        AssistantDiscoveryStatus.Analyzed => DiscoveryStatusAnalyzed,
        AssistantDiscoveryStatus.Ignored => DiscoveryStatusIgnored,
        AssistantDiscoveryStatus.Tracked => DiscoveryStatusTracked,
        AssistantDiscoveryStatus.NeedMoreInfo => "待补充信息",
        AssistantDiscoveryStatus.TaskCreated => "已派单",
        AssistantDiscoveryStatus.Repairing => "处理中",
        AssistantDiscoveryStatus.Recovered => "已恢复待复核",
        AssistantDiscoveryStatus.Closed => "已闭环",
        _ => DiscoveryStatusPending,
    };

    public static string DiscoveryLabelDevice => Strings.AssistantUi_DiscoveryLabelDevice;
    public static string DiscoveryLabelDuration => Strings.AssistantUi_DiscoveryLabelDuration;
    public static string DiscoveryLabelStatus => Strings.AssistantUi_DiscoveryLabelStatus;
    public static string DiscoveryLabelEvidence => Strings.AssistantUi_DiscoveryLabelEvidence;
    public static string DiscoveryExpand => Strings.AssistantUi_DiscoveryExpand;
    public static string DiscoveryCollapse => Strings.AssistantUi_DiscoveryCollapse;
    public static string DiscoveryAnalyze => Strings.AssistantUi_DiscoveryAnalyze;
    public static string DiscoveryIgnore => Strings.AssistantUi_DiscoveryIgnore;
    public static string DiscoveryDurationEmpty => Strings.AssistantUi_DiscoveryDurationEmpty;
    public static string DiscoveryDurationMinutes => Strings.AssistantUi_DiscoveryDurationMinutes;
    public static string DiscoveryMetricFormat => Strings.AssistantUi_DiscoveryMetricFormat;
    public static string DiscoveryMetricBaselineFormat => Strings.AssistantUi_DiscoveryMetricBaselineFormat;
    public static string DiscoverySuggestionTitle => Strings.AssistantUi_DiscoverySuggestionTitle;
    public static string DiscoverySuggestionSummary => Strings.AssistantUi_DiscoverySuggestionSummary;
    public static string DiscoverySuggestionAction => Strings.AssistantUi_DiscoverySuggestionAction;
    public static string DiscoveryAnalyzeQuestion => Strings.AssistantUi_DiscoveryAnalyzeQuestion;
    public static string DiscoveryActionDone => Strings.AssistantUi_DiscoveryActionDone;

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
    public static string DiagnosisTitle => Strings.AssistantUi_DiagnosisTitle;
    public static string DiagnosisHint => Strings.AssistantUi_DiagnosisHint;
    public static string DiagnosisDeviceLabel => Strings.AssistantUi_DiagnosisDeviceLabel;
    public static string DiagnosisPeriodLabel => Strings.AssistantUi_DiagnosisPeriodLabel;
    public static string DiagnosisRun => Strings.AssistantUi_DiagnosisRun;
    public static string DiagnosisEmpty => Strings.AssistantUi_DiagnosisEmpty;
    public static string DiagnosisLoading => Strings.AssistantUi_DiagnosisLoading;
    public static string DiagnosisAllDevices => Strings.AssistantUi_DiagnosisAllDevices;
    public static string DiagnosisPeriodToday => Strings.AssistantUi_DiagnosisPeriodToday;
    public static string DiagnosisPeriodYesterday => Strings.AssistantUi_DiagnosisPeriodYesterday;
    public static string DiagnosisPeriodCurrentShift => Strings.AssistantUi_DiagnosisPeriodCurrentShift;
    public static string DiagnosisPeriodLast24 => Strings.AssistantUi_DiagnosisPeriodLast24;
    public static string DiagnosisPeriodTodayQuery => Strings.AssistantUi_DiagnosisPeriodTodayQuery;
    public static string DiagnosisPeriodYesterdayQuery => Strings.AssistantUi_DiagnosisPeriodYesterdayQuery;
    public static string DiagnosisPeriodCurrentShiftQuery => Strings.AssistantUi_DiagnosisPeriodCurrentShiftQuery;
    public static string DiagnosisTimelineTitle => Strings.AssistantUi_DiagnosisTimelineTitle;
    public static string DiagnosisCausesTitle => Strings.AssistantUi_DiagnosisCausesTitle;
    public static string DiagnosisNoTimeline => Strings.AssistantUi_DiagnosisNoTimeline;
    public static string DiagnosisFirstOut => Strings.AssistantUi_DiagnosisFirstOut;
    public static string DiagnosisAlarmCountFormat => Strings.AssistantUi_DiagnosisAlarmCountFormat;
    public static string DiagnosisConfidenceFormat => Strings.AssistantUi_DiagnosisConfidenceFormat;
    public static string DiagnosisEvidenceTitle => Strings.AssistantUi_DiagnosisEvidenceTitle;
    public static string DiagnosisChecksTitle => Strings.AssistantUi_DiagnosisChecksTitle;
    public static string DiagnosisSourceLabel => Strings.AssistantUi_DiagnosisSourceLabel;
    public static string DiagnosisSourceFeedback => Strings.AssistantUi_DiagnosisSourceFeedback;
    public static string DiagnosisSourceStatistics => Strings.AssistantUi_DiagnosisSourceStatistics;
    public static string DiagnosisGeneratedAtFormat => Strings.AssistantUi_DiagnosisGeneratedAtFormat;
    public static string DiagnosisNoAlarmText => Strings.AssistantUi_DiagnosisNoAlarmText;
    public static string DiagnosisExportTitle => Strings.AssistantUi_DiagnosisExportTitle;
    public static string DiagnosisExportSucceeded => Strings.AssistantUi_DiagnosisExportSucceeded;
    public static string DiagnosisExportFailed => Strings.AssistantUi_DiagnosisExportFailed;
    public static string DiagnosisUnavailable => Strings.AssistantUi_DiagnosisUnavailable;
    public static string DiagnosisFailed => Strings.AssistantUi_DiagnosisFailed;
    public static string DiagnosisTimeLineFormat => Strings.AssistantUi_DiagnosisTimeLineFormat;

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
    public static string ReportsTitle => Strings.AssistantUi_ReportsTitle;
    public static string ReportsHint => Strings.AssistantUi_ReportsHint;
    public static string ReportKindLabel => Strings.AssistantUi_ReportKindLabel;
    public static string ReportDeviceLabel => Strings.AssistantUi_ReportDeviceLabel;
    public static string ReportDaily => Strings.AssistantUi_ReportDaily;
    public static string ReportWeekly => Strings.AssistantUi_ReportWeekly;
    public static string ReportHandover => Strings.AssistantUi_ReportHandover;
    public static string ReportGenerate => Strings.AssistantUi_ReportGenerate;
    public static string ReportExport => Strings.AssistantUi_ReportExport;
    public static string ReportEmpty => Strings.AssistantUi_ReportEmpty;
    public static string ReportGenerating => Strings.AssistantUi_ReportGenerating;
    public static string ReportUnavailable => Strings.AssistantUi_ReportUnavailable;
    public static string ReportFailed => Strings.AssistantUi_ReportFailed;
    public static string ReportExportSucceeded => Strings.AssistantUi_ReportExportSucceeded;
    public static string ReportExportFailed => Strings.AssistantUi_ReportExportFailed;
    public static string ReportSavedTitle => Strings.AssistantUi_ReportSavedTitle;
    public static string ReportSavedEmpty => Strings.AssistantUi_ReportSavedEmpty;
    public static string ReportSavedCountFormat => Strings.AssistantUi_ReportSavedCountFormat;
    public static string ReportSavedItemFormat => Strings.AssistantUi_ReportSavedItemFormat;
    public static string ReportSavedAtFormat => Strings.AssistantUi_ReportSavedAtFormat;
    public static string ReportAllDevices => Strings.AssistantUi_ReportAllDevices;
    public static string ReportPeriodDaily => Strings.AssistantUi_ReportPeriodDaily;
    public static string ReportPeriodWeekly => Strings.AssistantUi_ReportPeriodWeekly;
    public static string ReportPeriodHandover => Strings.AssistantUi_ReportPeriodHandover;
    public static string ReportTitleDaily => Strings.AssistantUi_ReportTitleDaily;
    public static string ReportTitleWeekly => Strings.AssistantUi_ReportTitleWeekly;
    public static string ReportTitleHandover => Strings.AssistantUi_ReportTitleHandover;
    public static string ReportHeaderGeneratedAt => Strings.AssistantUi_ReportHeaderGeneratedAt;
    public static string ReportHeaderDevice => Strings.AssistantUi_ReportHeaderDevice;
    public static string ReportHeaderPeriod => Strings.AssistantUi_ReportHeaderPeriod;
    public static string ReportSectionOutput => Strings.AssistantUi_ReportSectionOutput;
    public static string ReportSectionOee => Strings.AssistantUi_ReportSectionOee;
    public static string ReportSectionAlarms => Strings.AssistantUi_ReportSectionAlarms;
    public static string ReportSectionOrders => Strings.AssistantUi_ReportSectionOrders;
    public static string ReportSectionAnomalies => Strings.AssistantUi_ReportSectionAnomalies;
    public static string ReportSectionOutputQuestion => Strings.AssistantUi_ReportSectionOutputQuestion;
    public static string ReportSectionUnavailable => Strings.AssistantUi_ReportSectionUnavailable;
    public static string ReportAnomaliesEmpty => Strings.AssistantUi_ReportAnomaliesEmpty;
    public static string ReportAnomalyLineFormat => Strings.AssistantUi_ReportAnomalyLineFormat;
    public static string ReportFooter => Strings.AssistantUi_ReportFooter;
    public static string ReportContentUnavailable => Strings.AssistantUi_ReportContentUnavailable;

    public static string ReportKindName(AssistantReportKind kind) => kind switch
    {
        AssistantReportKind.Weekly => ReportWeekly,
        AssistantReportKind.Handover => ReportHandover,
        _ => ReportDaily,
    };

    // ── 设备知识库页 ──
    public static string KnowledgeTitle => Strings.AssistantUi_KnowledgeTitle;
    public static string KnowledgeHint => Strings.AssistantUi_KnowledgeHint;
    public static string KnowledgeSearch => Strings.AssistantUi_KnowledgeSearch;
    public static string KnowledgeRefresh => Strings.AssistantUi_KnowledgeRefresh;
    public static string KnowledgeSearchPlaceholder => Strings.AssistantUi_KnowledgeSearchPlaceholder;
    public static string KnowledgeDocsTitle => Strings.AssistantUi_KnowledgeDocsTitle;
    public static string KnowledgeHitsTitle => Strings.AssistantUi_KnowledgeHitsTitle;
    public static string KnowledgeEmpty => Strings.AssistantUi_KnowledgeEmpty;
    public static string KnowledgeHitsEmpty => Strings.AssistantUi_KnowledgeHitsEmpty;
    public static string KnowledgeSearchPrompt => Strings.AssistantUi_KnowledgeSearchPrompt;
    public static string KnowledgeDocCountFormat => Strings.AssistantUi_KnowledgeDocCountFormat;
    public static string KnowledgeDocMetaFormat => Strings.AssistantUi_KnowledgeDocMetaFormat;
    public static string KnowledgeDocMetaNoPagesFormat => Strings.AssistantUi_KnowledgeDocMetaNoPagesFormat;
    public static string KnowledgeHitPageFormat => Strings.AssistantUi_KnowledgeHitPageFormat;
    public static string KnowledgeHitSectionFormat => Strings.AssistantUi_KnowledgeHitSectionFormat;
    public static string KnowledgeHitMetaFormat => Strings.AssistantUi_KnowledgeHitMetaFormat;
    public static string KnowledgeLoadFailed => Strings.AssistantUi_KnowledgeLoadFailed;
    public static string KnowledgeSearchFailed => Strings.AssistantUi_KnowledgeSearchFailed;
    public static string KnowledgeUnavailable => Strings.AssistantUi_KnowledgeUnavailable;
    public static string KnowledgeQueryTooLong => Strings.AssistantUi_KnowledgeQueryTooLong;

    // ── 分析执行过程 / 操作反馈 ──
    public static string ActionFeedbackClose => Strings.AssistantUi_ActionFeedbackClose;
    public static string DetailPanelTitle => Strings.AssistantUi_DetailPanelTitle;
}

/// <summary>主动发现卡片的处理状态。</summary>
public enum AssistantDiscoveryStatus
{
    Pending = 0,
    Analyzed = 1,
    Ignored = 2,
    Tracked = 3,
    NeedMoreInfo = 4,
    TaskCreated = 5,
    Repairing = 6,
    Recovered = 7,
    Closed = 8,
}

/// <summary>主动发现卡片上一项指标的展示视图。</summary>
public readonly record struct DiscoveryMetricView(string Name, double Observed, double? Baseline, string Unit);
