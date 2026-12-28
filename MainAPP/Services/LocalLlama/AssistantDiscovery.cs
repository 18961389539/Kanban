using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Kanban.Collector.Core.Models;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>主动发现卡片严重度：高 / 中 / 低 / 建议。</summary>
public enum AssistantDiscoverySeverity
{
    Suggestion = 0,
    Low = 1,
    Medium = 2,
    High = 3,
}

/// <summary>主动发现卡片：异常或改善机会，支持展开证据与查看处理状态。</summary>
public sealed partial class AssistantDiscoveryCard : ObservableObject
{
    public AssistantDiscoveryCard(
        string id,
        AssistantDiscoverySeverity severity,
        string deviceName,
        string deviceId,
        string title,
        string summary,
        string durationText,
        string explanation,
        IReadOnlyList<string> evidenceLines,
        string actionQuestion,
        bool isSuggestion = false,
        AnomalyEvent? source = null)
    {
        Id = id;
        Severity = severity;
        DeviceName = deviceName;
        DeviceId = deviceId;
        Title = title;
        Summary = summary;
        DurationText = durationText;
        Explanation = explanation;
        Evidence = new ObservableCollection<string>(evidenceLines);
        ActionQuestion = actionQuestion;
        IsSuggestion = isSuggestion;
        Source = source;
        _status = source?.IsIgnored == true ? AssistantDiscoveryStatus.Ignored : AssistantDiscoveryStatus.Pending;
        _statusText = AssistantUiVocabulary.DiscoveryStatus(_status);
    }

    public string Id { get; }

    public AssistantDiscoverySeverity Severity { get; }

    public string SeverityKey => Severity.ToString();

    public string SeverityText => AssistantUiVocabulary.DiscoverySeverity(Severity);

    public string DeviceName { get; }

    public string DeviceId { get; }

    public string Title { get; }

    public string Summary { get; }

    public string DurationText { get; }

    public string Explanation { get; }

    public ObservableCollection<string> Evidence { get; }

    public string ActionQuestion { get; }

    public bool IsSuggestion { get; }

    public AnomalyEvent? Source { get; }

    public bool HasExplanation => Explanation.Length > 0;

    public bool HasEvidence => Evidence.Count > 0;

    public bool CouldAnalyze => !IsSuggestion && !string.IsNullOrWhiteSpace(ActionQuestion);

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private AssistantDiscoveryStatus _status;

    [ObservableProperty]
    private string _statusText;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _workflowNote = "";

    [ObservableProperty]
    private string _linkedTaskId = "";

    [ObservableProperty]
    private string _linkedCaseId = "";

    [ObservableProperty]
    private string _repairSummary = "";

    public string StatusKey => Status.ToString();

    public bool IsIgnored => Status == AssistantDiscoveryStatus.Ignored;

    public bool IsClosed => Status == AssistantDiscoveryStatus.Closed;

    public bool HasWorkflowNote => !string.IsNullOrWhiteSpace(WorkflowNote);

    public bool IsEvidenceSufficient => Evidence.Count >= 2 || HasExplanation;

    public bool CanAnalyze => !IsBusy && !IsIgnored && !IsClosed && !string.IsNullOrWhiteSpace(ActionQuestion);

    public bool CanIgnore => Source != null && !IsBusy && !IsIgnored && !IsClosed;

    public bool CanCreateTask => !IsBusy && !IsIgnored && !IsClosed && Status is AssistantDiscoveryStatus.Pending or AssistantDiscoveryStatus.Analyzed or AssistantDiscoveryStatus.NeedMoreInfo;

    public bool CanRecordRepair => !IsBusy && !IsIgnored && !IsClosed && Status == AssistantDiscoveryStatus.TaskCreated;

    public bool CanVerifyRecovery => !IsBusy && !IsIgnored && !IsClosed && Status is AssistantDiscoveryStatus.TaskCreated or AssistantDiscoveryStatus.Repairing;

    public bool CanCloseAndAccumulate => !IsBusy && !IsIgnored && !IsClosed && Status == AssistantDiscoveryStatus.Recovered;

    public string ToggleText => IsExpanded ? AssistantUiVocabulary.DiscoveryCollapse : AssistantUiVocabulary.DiscoveryExpand;

    public void SetStatus(AssistantDiscoveryStatus status)
    {
        Status = status;
        StatusText = AssistantUiVocabulary.DiscoveryStatus(status);
    }

    partial void OnStatusChanged(AssistantDiscoveryStatus value)
    {
        OnPropertyChanged(nameof(StatusKey));
        OnPropertyChanged(nameof(IsIgnored));
        OnPropertyChanged(nameof(IsClosed));
        OnPropertyChanged(nameof(CanAnalyze));
        OnPropertyChanged(nameof(CanIgnore));
        OnPropertyChanged(nameof(CanCreateTask));
        OnPropertyChanged(nameof(CanRecordRepair));
        OnPropertyChanged(nameof(CanVerifyRecovery));
        OnPropertyChanged(nameof(CanCloseAndAccumulate));
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanAnalyze));
        OnPropertyChanged(nameof(CanIgnore));
        OnPropertyChanged(nameof(CanCreateTask));
        OnPropertyChanged(nameof(CanRecordRepair));
        OnPropertyChanged(nameof(CanVerifyRecovery));
        OnPropertyChanged(nameof(CanCloseAndAccumulate));
    }

    partial void OnWorkflowNoteChanged(string value) => OnPropertyChanged(nameof(HasWorkflowNote));

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ToggleText));
}

/// <summary>
/// 把主动监测事件与设备运行快照整理成主动发现卡片：
/// 异常事件按严重度映射到高/中/低；无异常但存在待机损失或偏低 OEE 的设备生成“建议”卡片。
/// </summary>
public static class AssistantDiscoveryBuilder
{
    public static IReadOnlyList<AssistantDiscoveryCard> Build(
        IReadOnlyList<AnomalyEvent>? events,
        IReadOnlyList<Device>? devices = null,
        IReadOnlyDictionary<string, DeviceRuntime>? runtimes = null,
        DateTime? now = null)
    {
        var cards = new List<AssistantDiscoveryCard>();
        var eventList = events ?? [];
        var current = now ?? DateTime.Now;
        foreach (var evt in eventList)
        {
            if (string.IsNullOrWhiteSpace(evt.DeviceName))
                continue;
            cards.Add(FromEvent(evt, current));
        }

        var existingDevices = new HashSet<string>(
            cards.Select(card => card.DeviceName),
            StringComparer.OrdinalIgnoreCase);
        if (devices != null && runtimes != null)
        {
            foreach (var device in devices)
            {
                if (string.IsNullOrWhiteSpace(device.Name) || existingDevices.Contains(device.Name))
                    continue;
                if (!runtimes.TryGetValue(device.Id, out var runtime) || runtime == null)
                    continue;
                if (BuildSuggestion(device, runtime) is { } suggestion)
                    cards.Add(suggestion);
            }
        }

        return cards
            .OrderByDescending(card => card.Severity)
            .ThenBy(card => card.DurationText.Length == 0 ? 0 : 1)
            .ToList();
    }

    private static AssistantDiscoveryCard FromEvent(AnomalyEvent evt, DateTime now)
    {
        var severity = MapSeverity(evt.Severity);
        var duration = DurationOf(evt, now);
        var evidence = new List<string>();
        foreach (var metric in evt.Metrics)
        {
            evidence.Add(AssistantUiVocabulary.FormatMetric(
                new DiscoveryMetricView(metric.Name, metric.Observed, metric.Baseline, metric.Unit)));
        }
        foreach (var line in evt.Evidence)
        {
            if (!string.IsNullOrWhiteSpace(line))
                evidence.Add(line);
        }

        var title = AssistantMonitoringVocabulary.RuleName(evt.Rule);
        var summary = AssistantMonitoringVocabulary.FormatSummary(evt);
        var question = string.IsNullOrWhiteSpace(evt.ActionQuestion)
            ? string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                AssistantUiVocabulary.DiscoveryAnalyzeQuestion,
                evt.DeviceName,
                title)
            : evt.ActionQuestion;
        return new AssistantDiscoveryCard(
            evt.Id,
            severity,
            evt.DeviceName,
            evt.DeviceId,
            title,
            summary,
            duration,
            evt.Explanation ?? "",
            evidence,
            question,
            isSuggestion: false,
            source: evt);
    }

    private static AssistantDiscoveryCard? BuildSuggestion(Device device, DeviceRuntime runtime)
    {
        var totalTime = runtime.RunTime + runtime.AlarmTime + runtime.PausedTime;
        var pausedRatio = totalTime > 0 ? runtime.PausedTime / totalTime : 0;
        var oee = runtime.Oee * 100;
        var produced = runtime.TotalOkProduction + runtime.TotalNgProduction;
        var lowOee = produced > 0 && oee > 0 && oee < 65;
        var highPaused = totalTime > 0 && runtime.PausedTime >= 60 && pausedRatio >= 0.2;
        if (!lowOee && !highPaused)
            return null;

        var summary = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            AssistantUiVocabulary.DiscoverySuggestionSummary,
            oee,
            pausedRatio * 100);
        var evidence = new List<string>
        {
            string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                AssistantUiVocabulary.DiscoveryMetricFormat,
                AssistantMonitoringVocabulary.MetricOeeCurrent,
                oee.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
                AssistantMonitoringVocabulary.UnitPercent),
            string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                AssistantUiVocabulary.DiscoveryMetricFormat,
                AssistantMonitoringVocabulary.MetricDowntimeMinutes,
                Math.Round(pausedRatio * 100, 1).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
                AssistantMonitoringVocabulary.UnitPercent),
        };
        var question = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            AssistantUiVocabulary.DiscoverySuggestionAction,
            device.Name.Trim());
        return new AssistantDiscoveryCard(
            "suggestion-" + device.Id,
            AssistantDiscoverySeverity.Suggestion,
            device.Name.Trim(),
            device.Id,
            AssistantUiVocabulary.DiscoverySuggestionTitle,
            summary,
            AssistantUiVocabulary.DiscoveryDurationEmpty,
            "",
            evidence,
            question,
            isSuggestion: true);
    }

    private static AssistantDiscoverySeverity MapSeverity(AnomalySeverity severity) => severity switch
    {
        AnomalySeverity.Critical => AssistantDiscoverySeverity.High,
        AnomalySeverity.High => AssistantDiscoverySeverity.High,
        AnomalySeverity.Medium => AssistantDiscoverySeverity.Medium,
        _ => AssistantDiscoverySeverity.Low,
    };

    private static string DurationOf(AnomalyEvent evt, DateTime now)
    {
        var end = evt.WindowEnd > evt.WindowStart ? evt.WindowEnd : evt.DetectedAt > evt.WindowStart ? evt.DetectedAt : now;
        var start = evt.WindowStart > DateTime.MinValue ? evt.WindowStart : evt.DetectedAt;
        var duration = end - start;
        return AssistantUiVocabulary.FormatDuration(duration);
    }
}
