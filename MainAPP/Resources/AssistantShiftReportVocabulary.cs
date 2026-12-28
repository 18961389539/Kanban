using System.Globalization;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>
/// 交接班报告（P0-06）的全部中文文案与格式化逻辑。
/// MainAPP/Services 与 ViewModels 受本地化守卫扫描，中文统一放在 Resources。
/// </summary>
public static class AssistantShiftReportVocabulary
{
    // ── 设置开关 ──
    public static string EnableLabel => Strings.AssistantSr_EnableLabel;
    public static string EnableTooltip => Strings.AssistantSr_EnableTooltip;

    // ── 页面文案 ──
    public const string UiSubtitle = "班次结束后自动生成；下一班登录即可查看指标、问题与重点关注。";
    public static string UiTypeShift => Strings.AssistantSr_UiTypeShift;
    public static string UiTypeDaily => Strings.AssistantSr_UiTypeDaily;
    public static string UiTypeWeekly => Strings.AssistantSr_UiTypeWeekly;
    public const string UiHistory = "历史报告";
    public const string UiRefresh = "刷新";
    public const string UiExportMd = "导出 Markdown";
    public const string UiExportTxt = "导出 TXT";
    public const string UiExportCsv = "导出 CSV";
    public const string UiNoReports = "暂无交接班报告，班次结束后自动生成。";
    public const string UiColumnTitle = "报告";
    public const string UiColumnPeriod = "生产时间";
    public const string UiColumnGenerated = "生成时间";
    public const string UiColumnSource = "来源";
    public const string UiColumnChange = "变化";
    public const string UiColumnCurrent = "本班";
    public const string UiColumnPrevious = "上一班";
    public const string UiColumnMetric = "指标";
    public const string UiEmptyContent = "请选择左侧的一份报告查看详细内容。";
    public const string UiExportDone = "报告已导出到：{0}";
    public const string UiExportFailed = "导出失败：{0}";
    public const string UiColumnShift = "班次";

    // ── 报告类型与标题 ──
    public const string ReportTypeShift = "班次报告";
    public const string ReportTypeDaily = "日报";
    public const string ReportTypeWeekly = "周报";
    public const string ShiftReportTitle = "{0}生产交接报告";
    public const string DailyReportTitle = "{0}生产日报";
    public const string WeeklyReportTitle = "{0}至{1}生产周报";
    public const string ProductionTimeLine = "生产时间：{0:yyyy-MM-dd HH:mm}—{1:HH:mm}";
    public const string PeriodLine = "统计范围：{0:yyyy-MM-dd HH:mm}—{1:yyyy-MM-dd HH:mm}";
    public const string GeneratedLine = "生成时间：{0:yyyy-MM-dd HH:mm:ss}（{1}）";
    public const string GeneratedByRule = "基础统计";
    public const string GeneratedByLlm = "AI 增强";
    public const string BackfillTag = "补生成";
    public const string NoDataNotice = "该时段没有生产、状态或报警记录。";

    // ── 指标表 ──
    public const string MetricHeaderLine = "指标\t本班\t上一班\t变化";
    public const string MetricOutput = "产量";
    public const string MetricPassRate = "合格率";
    public const string MetricOee = "OEE";
    public const string MetricDowntime = "停机时间";
    public const string MetricAlarmCount = "报警次数";
    public const string MetricOkCount = "合格品";
    public const string MetricNgCount = "不良品";
    public const string ValuePieces = "{0:N0}";
    public const string ValuePercent = "{0:0.0%}";
    public const string ValueMinutes = "{0:0}分钟";
    public const string ValueCount = "{0}次";
    public const string DeltaPercent = "{0:+0.0%;-0.0%;0.0%}";
    public const string DeltaPoints = "{0:+0.0;-0.0;0.0}个百分点";
    public const string DeltaMinutes = "{0:+0;-0;0}分钟";
    public const string DeltaCount = "{0:+0;-0;0}次";
    public const string DeltaNone = "—";
    public const string DeltaNew = "新增";

    // ── 报告段落 ──
    public const string SectionIssues = "本班主要问题";
    public const string SectionFocus = "下一班重点关注";
    public const string SectionShiftSummary = "各班次汇总";
    public const string SectionDailySummary = "每日汇总";
    public const string SectionNoIssues = "本班未发现明显异常。";
    public const string SectionNoFocus = "下一班按常规巡检即可。";
    public const string ItemNumbered = "{0}. {1}";
    public const string ItemBulleted = "- {0}";
    public const string TableSeparator = " | ";
    public const string ShiftSummaryRow = "{0}（{1:HH:mm}—{2:HH:mm}）：产量 {3:N0}，合格率 {4:0.0%}，OEE {5:0.0%}，停机 {6:0}分钟，报警 {7}次";
    public const string DailySummaryRow = "{0:yyyy-MM-dd}：产量 {1:N0}，合格率 {2:0.0%}，OEE {3:0.0%}，停机 {4:0}分钟，报警 {5}次";

    // ── 规则生成的问题/关注文案 ──
    public const string IssueAlarmRepeated = "设备{0}「{1}」报警发生 {2} 次。";
    public const string IssueAlarmCountHigh = "全班报警 {0} 次，较上一班增加 {1} 次。";
    public const string IssueDowntimeHigh = "停机时间 {0} 分钟，较上一班增加 {1} 分钟。";
    public const string IssueQualityDrop = "设备{0}合格率降至 {1:0.0%}，较上一班下降 {2:0.0} 个百分点（不良 {3} 件）。";
    public const string IssueOutputDrop = "产量 {0:N0} 件，较上一班减少 {1:0.0%}。";
    public const string IssueOeeDrop = "OEE {0:0.0%}，较上一班下降 {1:0.0} 个百分点。";
    public const string IssueWorkOrderDelay = "工单{0}预计延期 {1} 分钟（剩余 {2:N0} 件，计划完成 {3:HH:mm}）。";
    public const string IssueWorkOrderOverdue = "工单{0}已超计划完成时间 {1} 分钟（剩余 {2:N0} 件）。";
    public const string FocusAlarmUnresolved = "设备{0}「{1}」报警问题尚未确认解决，需优先排查。";
    public const string FocusConsecutiveNg = "设备{0}出现连续不良，需关注合格率与缺陷分布。";
    public const string FocusWorkOrderRemaining = "工单{0}需跟踪剩余产量与交期。";
    public const string FocusDowntime = "停机时长偏高，需确认主要停机原因并跟进改善。";
    public const string FocusGeneral = "关注设备状态与报警恢复情况，确认交接事项。";

    // ── 导出文件 ──
    public const string ExportFilePrefix = "交接班报告";
    public const string ExportTypeShift = "班次";
    public const string ExportTypeDaily = "日报";
    public const string ExportTypeWeekly = "周报";
    public const string ExportNoReports = "还没有可导出的交接班报告。";
    public const string ExportNotFound = "没有找到对应的交接班报告：{0}";
    public const string ExportSaved = "已导出交接班报告：{0}";
    public const string ExportCsvHeader = "类型,标题,生产开始,生产结束,班次,产量,合格品,不良品,合格率,OEE,停机分钟,报警次数,生成时间,数据来源";

    // ── 助手工具 ──
    public const string ToolTitleQueryReport = "交接班报告";
    public const string ToolDescQueryReport = "查看已自动生成的交接班报告（班次报告/日报/周报）。period 可填“最新”“上一班”“昨天”“本周”“近7天”或 yyyy-MM-dd；留空取最新一份班次报告。所有角色可读。";
    public const string ToolTitleExportReport = "导出交接班报告";
    public const string ToolDescExportReport = "把指定的交接班报告保存到本机 Reports 目录，支持 md/txt/csv 格式；period 留空导出最新一份班次报告。";
    public const string ParamReportPeriod = "报告时间：最新、上一班、昨天、本周、近7天或 yyyy-MM-dd；留空取最新。";
    public const string ParamReportFormat = "导出格式：md、txt 或 csv；留空为 md。";
    public const string LlmPurposeHandover = "生成交接班报告";
    public const string QueryNoReport = "还没有生成交接班报告。";
    public const string QueryNotFound = "没有找到符合条件的交接班报告。";
    public const string PeriodKeywordLatest = "最新";
    public const string PeriodKeywordPreviousShift = "上一班";
    public const string PeriodKeywordYesterday = "昨天";
    public const string PeriodKeywordWeek = "本周";
    public const string PeriodKeywordRecent7 = "近7天";
    public const string PeriodKeywordDaily = "日报";
    public const string PeriodKeywordWeekly = "周报";

    // ── LLM 增强 ──
    public const string LlmSystemPrompt =
        "你是工厂生产交接班报告助手。请仅依据给定的统计数据与初步问题清单，用简洁、客观的中文补充「本班主要问题」和「下一班重点关注」。" +
        "不得编造统计中没有的设备编号、报警名称、工单号或数字，不得修改给定指标。" +
        "只输出严格 JSON 对象，格式为 {\"issues\":[\"问题1\",\"问题2\"],\"focus\":[\"关注1\",\"关注2\"]}，最多各 4 条，每条不超过 60 字。";
    public const string LlmUserTemplate =
        "报告标题：{0}\n时段：{1:yyyy-MM-dd HH:mm}—{2:HH:mm}\n" +
        "指标：产量 {3:N0}（上一班 {4:N0}），合格率 {5:0.0%}（上一班 {6:0.0%}），" +
        "OEE {7:0.0%}（上一班 {8:0.0%}），停机 {9:0}分钟（上一班 {10:0}分钟），" +
        "报警 {11}次（上一班 {12}次）。\n" +
        "初步问题：{13}\n初步关注：{14}\n" +
        "请返回 JSON。";
    public const string LlmListSeparator = "；";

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

    public static string FormatMetricValue(string metric, double value) => metric switch
    {
        MetricOutput => string.Format(CultureInfo.InvariantCulture, ValuePieces, (int)Math.Round(value)),
        MetricPassRate or MetricOee => string.Format(CultureInfo.InvariantCulture, ValuePercent, value),
        MetricDowntime => string.Format(CultureInfo.InvariantCulture, ValueMinutes, Math.Round(value)),
        MetricAlarmCount => string.Format(CultureInfo.InvariantCulture, ValueCount, (int)Math.Round(value)),
        _ => value.ToString("0.##", CultureInfo.InvariantCulture),
    };

    public static string FormatDelta(string metric, double current, double? previous)
    {
        if (previous is null)
            return DeltaNone;
        var diff = current - previous.Value;
        if (Math.Abs(diff) < 1e-9)
            return DeltaNone;
        return metric switch
        {
            MetricOutput => previous.Value <= 0
                ? DeltaNew
                : string.Format(CultureInfo.InvariantCulture, DeltaPercent, diff / previous.Value),
            MetricPassRate or MetricOee => string.Format(CultureInfo.InvariantCulture, DeltaPoints, diff * 100),
            MetricDowntime => string.Format(CultureInfo.InvariantCulture, DeltaMinutes, Math.Round(diff)),
            MetricAlarmCount => string.Format(CultureInfo.InvariantCulture, DeltaCount, (int)Math.Round(diff)),
            _ => DeltaNone,
        };
    }

    /// <summary>变化是否代表变差（用于界面警示着色）。</summary>
    public static bool IsWorse(string metric, double current, double? previous)
    {
        if (previous is null)
            return false;
        var diff = current - previous.Value;
        return metric switch
        {
            MetricOutput or MetricPassRate or MetricOee => diff < -1e-9,
            MetricDowntime or MetricAlarmCount => diff > 1e-9,
            _ => false,
        };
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
