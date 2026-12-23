using System.Globalization;
using System.IO;
using System.Text;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>分析报告类型：日报、周报、交接班报告。</summary>
public enum AssistantReportKind
{
    Daily = 0,
    Weekly = 1,
    Handover = 2,
}

/// <summary>生成好的分析报告（标题、Markdown 正文、生成时间与统计口径）。</summary>
public sealed record AssistantReport(
    AssistantReportKind Kind,
    string Title,
    string Content,
    DateTime GeneratedAt,
    string DeviceName,
    string Period);

/// <summary>
/// 本地确定性分析报告生成：复用既有事实查询与本地问答引擎，按日报/周报/交接班口径
/// 汇总产量质量、OEE 与停机、报警、工单进度、主动发现异常。不依赖大模型，可离线生成。
/// </summary>
public sealed class AssistantReportService
{
    private readonly IAssistantFactSheet? _facts;
    private readonly IAssistantQueryEngine? _query;
    private readonly AssistantMonitoringService? _monitoring;
    private readonly Func<DateTime> _clock;

    public AssistantReportService(
        IAssistantFactSheet? facts = null,
        IAssistantQueryEngine? query = null,
        AssistantMonitoringService? monitoring = null,
        Func<DateTime>? clock = null)
    {
        _facts = facts;
        _query = query;
        _monitoring = monitoring;
        _clock = clock ?? (() => DateTime.Now);
    }

    public AssistantReport Generate(
        AssistantReportKind kind,
        DateTime now,
        string? deviceName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var device = (deviceName ?? "").Trim();
        var (periodText, from, to, title) = Resolve(kind, now);
        var deviceLabel = device.Length == 0 ? AssistantUiVocabulary.ReportAllDevices : device;
        var builder = new StringBuilder();
        builder.AppendLine("# " + title);
        builder.AppendLine(string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ReportHeaderGeneratedAt, now));
        builder.AppendLine(string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ReportHeaderDevice, deviceLabel));
        builder.AppendLine(string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ReportHeaderPeriod, periodText));
        builder.AppendLine();

        AppendSection(builder, AssistantUiVocabulary.ReportSectionOutput,
            BuildOutput(now, periodText, device, cancellationToken));
        AppendSection(builder, AssistantUiVocabulary.ReportSectionOee,
            BuildFacts("query_oee", now, periodText, device, cancellationToken)
            + "\n" + BuildFacts("query_downtime", now, periodText, device, cancellationToken));
        AppendSection(builder, AssistantUiVocabulary.ReportSectionAlarms,
            BuildFacts("list_alarms", now, periodText, device, cancellationToken));
        AppendSection(builder, AssistantUiVocabulary.ReportSectionOrders,
            BuildFacts("list_work_orders", now, periodText, device, cancellationToken));
        AppendSection(builder, AssistantUiVocabulary.ReportSectionAnomalies,
            BuildAnomalies(from, to, device, now));
        builder.AppendLine(AssistantUiVocabulary.ReportFooter);
        return new AssistantReport(kind, title, builder.ToString().TrimEnd(), now, deviceLabel, periodText);
    }

    private static (string PeriodText, DateTime From, DateTime To, string Title) Resolve(AssistantReportKind kind, DateTime now)
    {
        switch (kind)
        {
            case AssistantReportKind.Weekly:
            {
                var weekStart = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
                return (
                    AssistantUiVocabulary.ReportPeriodWeekly,
                    weekStart,
                    now,
                    string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ReportTitleWeekly, weekStart, now));
            }
            case AssistantReportKind.Handover:
                return (
                    AssistantUiVocabulary.ReportPeriodHandover,
                    now.AddHours(-8),
                    now,
                    string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ReportTitleHandover, now));
            default:
            {
                var yesterday = now.Date.AddDays(-1);
                return (
                    AssistantUiVocabulary.ReportPeriodDaily,
                    yesterday,
                    yesterday.AddDays(1),
                    string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ReportTitleDaily, yesterday));
            }
        }
    }

    private string BuildOutput(DateTime now, string periodText, string device, CancellationToken cancellationToken)
    {
        if (_query == null)
            return AssistantUiVocabulary.ReportSectionUnavailable;
        try
        {
            var question = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ReportSectionOutputQuestion, periodText);
            if (device.Length > 0)
                question = device + " " + question;
            var answer = _query.Answer(now, question, device.Length == 0 ? null : device, cancellationToken);
            return string.IsNullOrWhiteSpace(answer) ? AssistantUiVocabulary.ReportSectionUnavailable : answer.Trim();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return AssistantUiVocabulary.ReportSectionUnavailable;
        }
    }

    private string BuildFacts(string kind, DateTime now, string periodText, string device, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_facts == null)
            return AssistantUiVocabulary.ReportSectionUnavailable;
        try
        {
            var text = _facts.ReadSection(kind, now, device.Length == 0 ? null : device, periodText, device.Length == 0 ? null : device);
            return string.IsNullOrWhiteSpace(text) ? AssistantUiVocabulary.ReportSectionUnavailable : text.Trim();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return AssistantUiVocabulary.ReportSectionUnavailable;
        }
    }

    private string BuildAnomalies(DateTime from, DateTime to, string device, DateTime now)
    {
        var events = _monitoring?.GetRecentEvents(100) ?? [];
        var lines = events
            .Where(evt => evt.DetectedAt >= from && evt.DetectedAt <= to)
            .Where(evt => device.Length == 0 || string.Equals(evt.DeviceName?.Trim(), device, StringComparison.OrdinalIgnoreCase))
            .OrderBy(evt => evt.DetectedAt)
            .Select(evt => string.Format(
                CultureInfo.InvariantCulture,
                AssistantUiVocabulary.ReportAnomalyLineFormat,
                evt.DetectedAt.ToString("HH:mm", CultureInfo.InvariantCulture),
                evt.DeviceName,
                AssistantMonitoringVocabulary.FormatSummary(evt)))
            .ToList();
        return lines.Count == 0 ? AssistantUiVocabulary.ReportAnomaliesEmpty : string.Join("\n", lines);
    }

    private static void AppendSection(StringBuilder builder, string title, string body)
    {
        builder.AppendLine("## " + title);
        builder.AppendLine(string.IsNullOrWhiteSpace(body) ? AssistantUiVocabulary.ReportSectionUnavailable : body.Trim());
        builder.AppendLine();
    }
}

/// <summary>把分析报告、诊断报告与回答导出为 Markdown 文件（配置目录下 Exports/AiReports）。</summary>
public static class AssistantReportExporter
{
    public static string DefaultDirectory(string? configDirectory = null)
        => Path.Combine(
            AppSettings.DataRoot,
            string.IsNullOrWhiteSpace(configDirectory) ? "Config" : configDirectory.Trim(),
            "Exports",
            "AiReports");

    public static string WriteText(string directory, string prefix, string content, DateTime now)
    {
        Directory.CreateDirectory(directory);
        var safePrefix = string.IsNullOrWhiteSpace(prefix) ? "report" : prefix.Trim();
        var stamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(directory, $"{safePrefix}-{stamp}.md");
        var suffix = 2;
        while (File.Exists(path))
        {
            path = Path.Combine(directory, $"{safePrefix}-{stamp}-{suffix}.md");
            suffix++;
        }

        File.WriteAllText(path, content ?? "", new UTF8Encoding(false));
        return path;
    }

    public static string ExportReport(AssistantReport report, string directory)
        => WriteText(directory, "report-" + report.Kind.ToString().ToLowerInvariant(), report.Content, report.GeneratedAt);

    public static string ExportAnalysis(string directory, string title, string question, string answer, string rawData, DateTime now)
    {
        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(title))
            builder.AppendLine("# " + title.Trim());
        if (!string.IsNullOrWhiteSpace(question))
            builder.AppendLine(string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.RawHeaderFormat, now) + "　" + question.Trim());
        if (!string.IsNullOrWhiteSpace(rawData))
        {
            builder.AppendLine();
            builder.AppendLine("## " + AssistantUiVocabulary.RawDataTitle);
            builder.AppendLine(rawData.Trim());
        }
        builder.AppendLine();
        builder.AppendLine("## " + AssistantUiVocabulary.DetailPanelTitle);
        builder.AppendLine((answer ?? "").Trim());
        return WriteText(directory, "analysis", builder.ToString().TrimEnd(), now);
    }
}
