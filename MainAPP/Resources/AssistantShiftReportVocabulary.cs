using System.Globalization;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// 交接班报告（P0-06）的界面文案、报告正文模板与格式化逻辑。
/// 所有面向用户与导出内容的文案均来自 Localization.csv 四语言译文；
/// 工具描述/周期关键词等模型侧中文语料见 <see cref="AssistantShiftReportPromptVocabulary"/>。
/// </summary>
public static class AssistantShiftReportVocabulary
{
    // ── 设置开关 ──
    public static string EnableLabel => Strings.AssistantSr_EnableLabel;
    public static string EnableTooltip => Strings.AssistantSr_EnableTooltip;

    // ── 页面文案 ──
    public static string UiSubtitle => Strings.AssistantSr_UiSubtitle;
    public static string UiTypeShift => Strings.AssistantSr_UiTypeShift;
    public static string UiTypeDaily => Strings.AssistantSr_UiTypeDaily;
    public static string UiTypeWeekly => Strings.AssistantSr_UiTypeWeekly;
    public static string UiHistory => Strings.AssistantSr_UiHistory;
    public static string UiRefresh => Strings.AssistantSr_UiRefresh;
    public static string UiExportMd => Strings.AssistantSr_UiExportMd;
    public static string UiExportTxt => Strings.AssistantSr_UiExportTxt;
    public static string UiExportCsv => Strings.AssistantSr_UiExportCsv;
    public static string UiNoReports => Strings.AssistantSr_UiNoReports;
    public static string UiColumnTitle => Strings.AssistantSr_UiColumnTitle;
    public static string UiColumnPeriod => Strings.AssistantSr_UiColumnPeriod;
    public static string UiColumnGenerated => Strings.AssistantSr_UiColumnGenerated;
    public static string UiColumnSource => Strings.AssistantSr_UiColumnSource;
    public static string UiColumnChange => Strings.AssistantSr_UiColumnChange;
    public static string UiColumnCurrent => Strings.AssistantSr_UiColumnCurrent;
    public static string UiColumnPrevious => Strings.AssistantSr_UiColumnPrevious;
    public static string UiColumnMetric => Strings.AssistantSr_UiColumnMetric;
    public static string UiEmptyContent => Strings.AssistantSr_UiEmptyContent;
    public static string UiExportDone => Strings.AssistantSr_UiExportDone;
    public static string UiExportFailed => Strings.AssistantSr_UiExportFailed;
    public static string UiColumnShift => Strings.AssistantSr_UiColumnShift;

    // ── 报告类型与标题 ──
    public static string ReportTypeShift => Strings.AssistantSr_ReportTypeShift;
    public static string ReportTypeDaily => Strings.AssistantSr_ReportTypeDaily;
    public static string ReportTypeWeekly => Strings.AssistantSr_ReportTypeWeekly;
    public static string ShiftReportTitle => Strings.AssistantSr_ShiftReportTitle;
    public static string DailyReportTitle => Strings.AssistantSr_DailyReportTitle;
    public static string WeeklyReportTitle => Strings.AssistantSr_WeeklyReportTitle;
    public static string ProductionTimeLine => Strings.AssistantSr_ProductionTimeLine;
    public static string PeriodLine => Strings.AssistantSr_PeriodLine;
    public static string GeneratedLine => Strings.AssistantSr_GeneratedLine;
    public static string GeneratedByRule => Strings.AssistantSr_GeneratedByRule;
    public static string GeneratedByLlm => Strings.AssistantSr_GeneratedByLlm;
    public static string BackfillTag => Strings.AssistantSr_BackfillTag;
    public static string NoDataNotice => Strings.AssistantSr_NoDataNotice;

    // ── 指标表 ──
    public static string MetricHeaderLine => Strings.AssistantSr_MetricHeaderLine;
    public static string MetricOutput => Strings.AssistantSr_MetricOutput;
    public static string MetricPassRate => Strings.AssistantSr_MetricPassRate;
    public static string MetricOee => Strings.AssistantSr_MetricOee;
    public static string MetricDowntime => Strings.AssistantSr_MetricDowntime;
    public static string MetricAlarmCount => Strings.AssistantSr_MetricAlarmCount;
    public static string MetricOkCount => Strings.AssistantSr_MetricOkCount;
    public static string MetricNgCount => Strings.AssistantSr_MetricNgCount;
    public static string ValuePieces => Strings.AssistantSr_ValuePieces;
    public static string ValuePercent => Strings.AssistantSr_ValuePercent;
    public static string ValueMinutes => Strings.AssistantSr_ValueMinutes;
    public static string ValueCount => Strings.AssistantSr_ValueCount;
    public static string DeltaPercent => Strings.AssistantSr_DeltaPercent;
    public static string DeltaPoints => Strings.AssistantSr_DeltaPoints;
    public static string DeltaMinutes => Strings.AssistantSr_DeltaMinutes;
    public static string DeltaCount => Strings.AssistantSr_DeltaCount;
    public static string DeltaNone => Strings.AssistantSr_DeltaNone;
    public static string DeltaNew => Strings.AssistantSr_DeltaNew;

    // ── 报告段落 ──
    public static string SectionIssues => Strings.AssistantSr_SectionIssues;
    public static string SectionFocus => Strings.AssistantSr_SectionFocus;
    public static string SectionShiftSummary => Strings.AssistantSr_SectionShiftSummary;
    public static string SectionDailySummary => Strings.AssistantSr_SectionDailySummary;
    public static string SectionNoIssues => Strings.AssistantSr_SectionNoIssues;
    public static string SectionNoFocus => Strings.AssistantSr_SectionNoFocus;
    public static string ItemNumbered => Strings.AssistantSr_ItemNumbered;
    public static string ItemBulleted => Strings.AssistantSr_ItemBulleted;
    public static string TableSeparator => Strings.AssistantSr_TableSeparator;
    public static string ShiftSummaryRow => Strings.AssistantSr_ShiftSummaryRow;
    public static string DailySummaryRow => Strings.AssistantSr_DailySummaryRow;

    // ── 规则生成的问题/关注文案 ──
    public static string IssueAlarmRepeated => Strings.AssistantSr_IssueAlarmRepeated;
    public static string IssueAlarmCountHigh => Strings.AssistantSr_IssueAlarmCountHigh;
    public static string IssueDowntimeHigh => Strings.AssistantSr_IssueDowntimeHigh;
    public static string IssueQualityDrop => Strings.AssistantSr_IssueQualityDrop;
    public static string IssueOutputDrop => Strings.AssistantSr_IssueOutputDrop;
    public static string IssueOeeDrop => Strings.AssistantSr_IssueOeeDrop;
    public static string IssueWorkOrderDelay => Strings.AssistantSr_IssueWorkOrderDelay;
    public static string IssueWorkOrderOverdue => Strings.AssistantSr_IssueWorkOrderOverdue;
    public static string FocusAlarmUnresolved => Strings.AssistantSr_FocusAlarmUnresolved;
    public static string FocusConsecutiveNg => Strings.AssistantSr_FocusConsecutiveNg;
    public static string FocusWorkOrderRemaining => Strings.AssistantSr_FocusWorkOrderRemaining;
    public static string FocusDowntime => Strings.AssistantSr_FocusDowntime;
    public static string FocusGeneral => Strings.AssistantSr_FocusGeneral;

    // ── 导出文件 ──
    public static string ExportFilePrefix => Strings.AssistantSr_ExportFilePrefix;
    public static string ExportTypeShift => Strings.AssistantSr_ExportTypeShift;
    public static string ExportTypeDaily => Strings.AssistantSr_ExportTypeDaily;
    public static string ExportTypeWeekly => Strings.AssistantSr_ExportTypeWeekly;
    public static string ExportNoReports => Strings.AssistantSr_ExportNoReports;
    public static string ExportNotFound => Strings.AssistantSr_ExportNotFound;
    public static string ExportSaved => Strings.AssistantSr_ExportSaved;
    public static string ExportCsvHeader => Strings.AssistantSr_ExportCsvHeader;

    // ── 助手工具 ──
    public static string ToolTitleQueryReport => Strings.AssistantToolTitle_query_shift_report;
    public static string ToolTitleExportReport => Strings.AssistantToolTitle_export_shift_report;
    public static string QueryNoReport => Strings.AssistantSr_QueryNoReport;
    public static string QueryNotFound => Strings.AssistantSr_QueryNotFound;

    // ── LLM 增强 ──
    public static string LlmSystemPrompt => Strings.AssistantSr_LlmSystemPrompt;
    public static string LlmUserTemplate => Strings.AssistantSr_LlmUserTemplate;
    public static string LlmListSeparator => Strings.AssistantSr_LlmListSeparator;

    public static string TypeName(AssistantReportType type) => type switch
    {
        AssistantReportType.Shift => ReportTypeShift,
        AssistantReportType.Daily => ReportTypeDaily,
        AssistantReportType.Weekly => ReportTypeWeekly,
        _ => ReportTypeShift,
    };

    public static string ExportTypeName(AssistantReportType type) => type switch
    {
        AssistantReportType.Shift => ExportTypeShift,
        AssistantReportType.Daily => ExportTypeDaily,
        AssistantReportType.Weekly => ExportTypeWeekly,
        _ => ExportTypeShift,
    };

    public static string Title(AssistantShiftReport report) => report.Type switch
    {
        AssistantReportType.Shift => string.Format(ShiftReportTitle, report.ShiftName),
        AssistantReportType.Daily => string.Format(DailyReportTitle, report.PeriodStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        AssistantReportType.Weekly => string.Format(WeeklyReportTitle,
            report.PeriodStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            report.PeriodEnd.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        _ => string.Format(ShiftReportTitle, report.ShiftName),
    };

    public static string FormatMetricValue(string metric, double value)
    {
        if (metric == MetricOutput)
            return string.Format(CultureInfo.InvariantCulture, ValuePieces, (int)Math.Round(value));
        if (metric == MetricPassRate || metric == MetricOee)
            return string.Format(CultureInfo.InvariantCulture, ValuePercent, value);
        if (metric == MetricDowntime)
            return string.Format(CultureInfo.InvariantCulture, ValueMinutes, Math.Round(value));
        if (metric == MetricAlarmCount)
            return string.Format(CultureInfo.InvariantCulture, ValueCount, (int)Math.Round(value));
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    public static string FormatDelta(string metric, double current, double? previous)
    {
        if (previous is null)
            return DeltaNone;
        var diff = current - previous.Value;
        if (Math.Abs(diff) < 1e-9)
            return DeltaNone;
        if (metric == MetricOutput)
            return previous.Value <= 0
                ? DeltaNew
                : string.Format(CultureInfo.InvariantCulture, DeltaPercent, diff / previous.Value);
        if (metric == MetricPassRate || metric == MetricOee)
            return string.Format(CultureInfo.InvariantCulture, DeltaPoints, diff * 100);
        if (metric == MetricDowntime)
            return string.Format(CultureInfo.InvariantCulture, DeltaMinutes, Math.Round(diff));
        if (metric == MetricAlarmCount)
            return string.Format(CultureInfo.InvariantCulture, DeltaCount, (int)Math.Round(diff));
        return DeltaNone;
    }

    /// <summary>变化是否代表变差（用于界面警示着色）。</summary>
    public static bool IsWorse(string metric, double current, double? previous)
    {
        if (previous is null)
            return false;
        var diff = current - previous.Value;
        if (metric == MetricOutput || metric == MetricPassRate || metric == MetricOee)
            return diff < -1e-9;
        if (metric == MetricDowntime || metric == MetricAlarmCount)
            return diff > 1e-9;
        return false;
    }

    /// <summary>报告正文（Markdown 兼容的纯文本；表格与示例一致用制表符分隔）。</summary>
    public static string FormatReport(AssistantShiftReport report)
    {
        var lines = new List<string>
        {
            Title(report),
            report.Type == AssistantReportType.Shift
                ? string.Format(CultureInfo.InvariantCulture, ProductionTimeLine, report.PeriodStart, report.PeriodEnd)
                : string.Format(CultureInfo.InvariantCulture, PeriodLine, report.PeriodStart, report.PeriodEnd),
            string.Format(CultureInfo.InvariantCulture, GeneratedLine, report.GeneratedAt,
                (report.UsedLlm ? GeneratedByLlm : GeneratedByRule) + (report.IsBackfill ? " / " + BackfillTag : "")),
            MetricHeaderLine,
        };
        var cur = report.Metrics;
        var prev = report.PreviousMetrics;
        AddMetricLine(lines, MetricOutput, cur.Output, prev?.Output);
        AddMetricLine(lines, MetricPassRate, cur.PassRate, prev?.PassRate);
        AddMetricLine(lines, MetricOee, cur.Oee, prev?.Oee);
        AddMetricLine(lines, MetricDowntime, cur.DowntimeMinutes, prev?.DowntimeMinutes);
        AddMetricLine(lines, MetricAlarmCount, cur.AlarmCount, prev?.AlarmCount);

        if (report.Type == AssistantReportType.Daily && report.SubReports.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add(SectionShiftSummary);
            foreach (var sub in report.SubReports)
            {
                lines.Add(string.Format(CultureInfo.InvariantCulture, ShiftSummaryRow,
                    sub.ShiftName, sub.PeriodStart, sub.PeriodEnd,
                    sub.Metrics.Output, sub.Metrics.PassRate, sub.Metrics.Oee,
                    sub.Metrics.DowntimeMinutes, sub.Metrics.AlarmCount));
            }
        }
        else if (report.Type == AssistantReportType.Weekly && report.SubReports.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add(SectionDailySummary);
            foreach (var sub in report.SubReports)
            {
                lines.Add(string.Format(CultureInfo.InvariantCulture, DailySummaryRow,
                    sub.PeriodStart, sub.Metrics.Output, sub.Metrics.PassRate, sub.Metrics.Oee,
                    sub.Metrics.DowntimeMinutes, sub.Metrics.AlarmCount));
            }
        }

        lines.Add(string.Empty);
        lines.Add(SectionIssues);
        if (report.Issues.Count == 0)
            lines.Add(SectionNoIssues);
        else
            for (var i = 0; i < report.Issues.Count; i++)
                lines.Add(string.Format(CultureInfo.InvariantCulture, ItemNumbered, i + 1, report.Issues[i]));

        lines.Add(string.Empty);
        lines.Add(SectionFocus);
        if (report.FocusPoints.Count == 0)
            lines.Add(SectionNoFocus);
        else
            foreach (var focus in report.FocusPoints)
                lines.Add(string.Format(CultureInfo.InvariantCulture, ItemBulleted, focus));

        return string.Join("\n", lines);
    }

    public static string FormatCsvHeader() => ExportCsvHeader;

    public static string FormatCsvRow(AssistantShiftReport report)
    {
        var cur = report.Metrics;
        string Cell(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
        return string.Join(",",
        [
            Cell(TypeName(report.Type)),
            Cell(Title(report)),
            Cell(report.PeriodStart.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            Cell(report.PeriodEnd.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            Cell(report.ShiftName),
            cur.Output.ToString(CultureInfo.InvariantCulture),
            cur.OkCount.ToString(CultureInfo.InvariantCulture),
            cur.NgCount.ToString(CultureInfo.InvariantCulture),
            cur.PassRate.ToString("0.0000", CultureInfo.InvariantCulture),
            cur.Oee.ToString("0.0000", CultureInfo.InvariantCulture),
            cur.DowntimeMinutes.ToString("0.0", CultureInfo.InvariantCulture),
            cur.AlarmCount.ToString(CultureInfo.InvariantCulture),
            Cell(report.GeneratedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
            Cell((report.UsedLlm ? GeneratedByLlm : GeneratedByRule) + (report.IsBackfill ? " / " + BackfillTag : "")),
        ]);
    }

    private static void AddMetricLine(List<string> lines, string metric, double current, double? previous)
        => lines.Add(string.Join("\t",
            metric,
            FormatMetricValue(metric, current),
            previous is null ? DeltaNone : FormatMetricValue(metric, previous.Value),
            FormatDelta(metric, current, previous)));
}
