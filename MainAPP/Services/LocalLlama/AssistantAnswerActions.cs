using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using MainAPP.Models;
using MainAPP.Resources;
using MainAPP.ViewModels;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;

namespace MainAPP.Services;

/// <summary>回答下方可执行的操作类型（P1-08 17.1）。</summary>
public enum AssistantAnswerActionKind
{
    ViewRawData = 0,
    ViewTrendChart = 1,
    OpenAlarmCenter = 2,
    OpenDeviceDetail = 3,
    ComparePreviousShift = 4,
    ExportReport = 5,
    CreateFollowUpTask = 6,
    MarkCorrect = 7,
    MarkWrong = 8,
}

/// <summary>一条回答的操作按钮：标签、所属回答、选中/可用状态。</summary>
public sealed partial class AssistantAnswerAction : ObservableObject
{
    public AssistantAnswerAction(AssistantAnswerActionKind kind, string label, AssistantTurn? turn = null)
    {
        Kind = kind;
        Label = label;
        Turn = turn;
    }

    public AssistantAnswerActionKind Kind { get; }

    public string Label { get; }

    public AssistantTurn? Turn { get; internal set; }

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private string _stateText = "";

    public bool HasStateText => StateText.Length > 0;

    public bool IsFeedback => Kind is AssistantAnswerActionKind.MarkCorrect or AssistantAnswerActionKind.MarkWrong;

    partial void OnStateTextChanged(string value) => OnPropertyChanged(nameof(HasStateText));
}

/// <summary>一次回答执行过的工具记录（用于“查看原始数据”和导出报告）。</summary>
public sealed record AssistantToolRecord(
    string Name,
    string Title,
    string ArgumentsJson,
    string Result,
    string Status);

/// <summary>回答操作按钮的显示规则：根据本次用到的工具与回答内容决定显示哪些操作。</summary>
public static class AssistantAnswerActionPlanner
{
    private static readonly string[] SeriesTools =
    [
        "query_output", "query_oee", "query_alarm_duration", "query_downtime", "list_snapshots",
    ];

    private static readonly string[] AlarmTools =
    [
        "list_alarms", "query_alarm_duration", "diagnose_alarms",
    ];

    private static readonly string[] DeviceTools =
    [
        "query_oee", "query_output", "query_downtime", "query_alarm_duration",
        "list_snapshots", "list_runtime", "list_status", "list_alarms",
        "list_device_config", "list_work_orders", "list_defects",
        AssistantQualityVocabulary.ToolQualityOverview,
        AssistantQualityVocabulary.ToolQualityTrend,
        AssistantQualityVocabulary.ToolDefectPareto,
        AssistantQualityVocabulary.ToolCompareShift,
        AssistantQualityVocabulary.ToolTraceBatch,
        AssistantQualityVocabulary.ToolDiagnoseRise,
    ];

    private static readonly string[] MemoryTools =
    [
        AssistantActionPolicy.ToolSaveMemory,
        AssistantActionPolicy.ToolFollowTopic,
        AssistantActionPolicy.ToolListMemories,
        AssistantActionPolicy.ToolForgetMemory,
    ];

    public static bool IsDataTool(string? toolName)
    {
        var name = (toolName ?? "").Trim();
        if (name.Length == 0)
            return false;
        if (MemoryTools.Contains(name, StringComparer.OrdinalIgnoreCase))
            return false;
        if (name.Equals(AssistantChartFactory.ToolName, StringComparison.OrdinalIgnoreCase))
            return true;
        if (Array.IndexOf(AssistantQualityVocabulary.ToolNames, name) >= 0)
            return true;
        return name.StartsWith("query_", StringComparison.OrdinalIgnoreCase)
               || name.StartsWith("list_", StringComparison.OrdinalIgnoreCase)
               || name.StartsWith("read_", StringComparison.OrdinalIgnoreCase)
               || name.StartsWith("search_", StringComparison.OrdinalIgnoreCase)
               || name.StartsWith("web_", StringComparison.OrdinalIgnoreCase)
               || name.StartsWith("diagnose_", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>按内容规划操作按钮；返回顺序即界面展示顺序。</summary>
    public static IReadOnlyList<AssistantAnswerActionKind> Plan(
        IReadOnlyCollection<string>? toolsUsed,
        string? answer,
        bool hasChart = false,
        int evidenceCount = 0,
        bool hasRawData = false,
        string? deviceName = null)
    {
        var tools = (toolsUsed ?? []).Where(name => !string.IsNullOrWhiteSpace(name)).ToList();
        var text = answer ?? "";
        var dataTools = tools.Where(IsDataTool).ToList();
        var hasData = dataTools.Count > 0;
        var hasAlarm = tools.Any(tool => AlarmTools.Contains(tool, StringComparer.OrdinalIgnoreCase))
                       || text.Contains(AssistantActionVocabulary.KeywordAlarm, StringComparison.Ordinal)
                       || text.Contains("alarm", StringComparison.OrdinalIgnoreCase);
        var hasDevice = !string.IsNullOrWhiteSpace(deviceName)
                        || tools.Any(tool => DeviceTools.Contains(tool, StringComparer.OrdinalIgnoreCase));
        var hasSeries = hasChart
                        || evidenceCount >= 2
                        || dataTools.Any(tool => SeriesTools.Contains(tool, StringComparer.OrdinalIgnoreCase));
        var analysis = hasData || hasChart || evidenceCount > 0 || text.Length >= 60;

        var actions = new List<AssistantAnswerActionKind>();
        if (hasData || hasRawData)
            actions.Add(AssistantAnswerActionKind.ViewRawData);
        if (hasSeries)
            actions.Add(AssistantAnswerActionKind.ViewTrendChart);
        if (hasAlarm)
            actions.Add(AssistantAnswerActionKind.OpenAlarmCenter);
        if (hasDevice)
            actions.Add(AssistantAnswerActionKind.OpenDeviceDetail);
        if (analysis)
            actions.Add(AssistantAnswerActionKind.ComparePreviousShift);
        if (analysis)
            actions.Add(AssistantAnswerActionKind.ExportReport);
        if (analysis)
            actions.Add(AssistantAnswerActionKind.CreateFollowUpTask);
        actions.Add(AssistantAnswerActionKind.MarkCorrect);
        actions.Add(AssistantAnswerActionKind.MarkWrong);
        return actions;
    }
}

/// <summary>把工具执行记录整理成“查看原始数据”面板与导出内容的文本。</summary>
public static class AssistantRawDataFormatter
{
    public static string Format(IReadOnlyList<AssistantToolRecord>? records, DateTime queriedAt)
    {
        if (records is null || records.Count == 0)
            return "";
        var builder = new StringBuilder();
        builder.AppendLine(string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.RawHeaderFormat, queriedAt));
        for (var i = 0; i < records.Count; i++)
        {
            var record = records[i];
            builder.AppendLine();
            builder.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                AssistantUiVocabulary.RawToolLineFormat,
                i + 1,
                string.IsNullOrWhiteSpace(record.Title) ? record.Name : record.Title,
                AssistantUiVocabulary.RawStatusName(record.Status)));
            if (!string.IsNullOrWhiteSpace(record.ArgumentsJson))
                builder.AppendLine(string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.RawArgsLineFormat, record.ArgumentsJson));
            builder.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                AssistantUiVocabulary.RawResultLineFormat,
                (record.Result ?? "").Trim()));
        }

        return builder.ToString().TrimEnd();
    }
}

/// <summary>从证据数据生成趋势图（回答里的“查看趋势图”按钮使用）。</summary>
public static class AssistantTrendBuilder
{
    public static PlotModel? Build(IReadOnlyList<AssistantEvidence>? evidence, string? title = null)
    {
        if (evidence is null || evidence.Count == 0)
            return null;
        var metricGroups = evidence
            .Where(item => item is not null)
            .GroupBy(item => item.Metric, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .ToList();
        if (metricGroups.Count == 0)
            return null;

        var model = new PlotModel
        {
            Title = string.IsNullOrWhiteSpace(title) ? AssistantUiVocabulary.TrendChartTitle : title,
            Background = OxyColors.Transparent,
            PlotAreaBackground = OxyColors.Transparent,
            TitleColor = ChartPalette.Text,
            TextColor = ChartPalette.Text,
            DefaultFont = "Microsoft YaHei",
            Padding = new OxyThickness(4),
        };

        var multiPoint = metricGroups.FirstOrDefault(group => group.Select(item => item.From).Distinct().Count() >= 2);
        if (multiPoint != null)
        {
            BuildTimeSeries(model, multiPoint);
            return model;
        }

        BuildMetricBars(model, metricGroups);
        return model;
    }

    private static void BuildTimeSeries(PlotModel model, IGrouping<string, AssistantEvidence> group)
    {
        var ordered = group.OrderBy(item => item.From).ToList();
        var labels = ordered
            .Select(item => item.From.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (labels.Count == 0)
            labels.Add("—");
        model.Axes.Add(new CategoryAxis
        {
            Position = AxisPosition.Bottom,
            ItemsSource = labels,
            TicklineColor = ChartPalette.Grid,
            MajorGridlineStyle = LineStyle.None,
            AxislineColor = ChartPalette.Grid,
            TextColor = ChartPalette.Text,
            Angle = labels.Any(label => label.Length > 6) ? -30 : 0,
        });
        model.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Left,
            TicklineColor = ChartPalette.Grid,
            MajorGridlineColor = ChartPalette.Grid,
            MajorGridlineStyle = LineStyle.Solid,
            AxislineColor = ChartPalette.Grid,
            TextColor = ChartPalette.Text,
        });

        var series = new LineSeries
        {
            Title = MetricLabel(group.Key),
            MarkerType = MarkerType.Circle,
            MarkerSize = 4,
            MarkerFill = ChartPalette.Run,
            Color = ChartPalette.Run,
            StrokeThickness = 2,
        };
        foreach (var item in ordered)
        {
            var index = labels.IndexOf(item.From.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture));
            if (index >= 0)
                series.Points.Add(new DataPoint(index, (double)item.Value));
        }

        model.Series.Add(series);
        AddLegend(model);
    }

    private static void BuildMetricBars(PlotModel model, IReadOnlyList<IGrouping<string, AssistantEvidence>> groups)
    {
        var labels = groups.Select(group => MetricLabel(group.Key)).ToList();
        model.Axes.Add(new CategoryAxis
        {
            Position = AxisPosition.Bottom,
            ItemsSource = labels,
            TicklineColor = ChartPalette.Grid,
            MajorGridlineStyle = LineStyle.None,
            AxislineColor = ChartPalette.Grid,
            TextColor = ChartPalette.Text,
        });
        model.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Left,
            TicklineColor = ChartPalette.Grid,
            MajorGridlineColor = ChartPalette.Grid,
            MajorGridlineStyle = LineStyle.Solid,
            AxislineColor = ChartPalette.Grid,
            TextColor = ChartPalette.Text,
        });
        var bars = new BarSeries
        {
            FillColor = ChartPalette.Run,
            StrokeColor = ChartPalette.Run,
            LabelPlacement = LabelPlacement.Inside,
        };
        foreach (var group in groups)
        {
            var item = group.First();
            bars.Items.Add(new BarItem((double)item.Value));
        }

        model.Series.Add(bars);
        AddLegend(model);
    }

    private static void AddLegend(PlotModel model)
    {
        model.Legends.Add(new Legend
        {
            LegendBackground = ChartPalette.LegendBackground,
            LegendBorder = ChartPalette.Grid,
            LegendTextColor = ChartPalette.Text,
            LegendPosition = LegendPosition.TopRight,
            LegendPlacement = LegendPlacement.Outside,
        });
    }

    private static string MetricLabel(string metric)
        => AssistantEvidenceVocabulary.MetricDisplayNames.TryGetValue(metric, out var name) ? name : metric;
}

/// <summary>日志/审计里对回答内容做摘要，便于标记反馈时定位到同一条回答。</summary>
public static class AssistantAnswerFingerprint
{
    public static string Of(string? question, string? answer)
    {
        var text = (question ?? "").Trim() + "\n" + (answer ?? "").Trim();
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes, 0, 8).ToLowerInvariant();
    }
}
