namespace MainAPP.Resources;

/// <summary>
/// 交接班报告的模型侧语料：工具描述、参数说明与周期关键词。
/// 这些文案用于给大模型传参和解析模型返回的周期词，不直接上屏，保持中文；
/// 面向用户/报告的文案统一在 <see cref="AssistantShiftReportVocabulary"/> 并走 Localization.csv。
/// </summary>
public static class AssistantShiftReportPromptVocabulary
{
    public const string ToolDescQueryReport = "查看已自动生成的交接班报告（班次报告/日报/周报）。period 可填“最新”“上一班”“昨天”“本周”“近7天”或 yyyy-MM-dd；留空取最新一份班次报告。所有角色可读。";
    public const string ToolDescExportReport = "把指定的交接班报告保存到本机 Reports 目录，支持 md/txt/csv 格式；period 留空导出最新一份班次报告。";
    public const string ParamReportPeriod = "报告时间：最新、上一班、昨天、本周、近7天或 yyyy-MM-dd；留空取最新。";
    public const string ParamReportFormat = "导出格式：md、txt 或 csv；留空为 md。";
    public const string LlmPurposeHandover = "生成交接班报告";

    public const string PeriodKeywordLatest = "最新";
    public const string PeriodKeywordPreviousShift = "上一班";
    public const string PeriodKeywordYesterday = "昨天";
    public const string PeriodKeywordWeek = "本周";
    public const string PeriodKeywordRecent7 = "近7天";
    public const string PeriodKeywordDaily = "日报";
    public const string PeriodKeywordWeekly = "周报";
}
