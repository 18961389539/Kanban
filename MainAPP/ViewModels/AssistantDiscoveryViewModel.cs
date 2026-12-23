using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Models;
using MainAPP.Resources;
using MainAPP.Services;

namespace MainAPP.ViewModels;

/// <summary>
/// 主动发现页签：展示后台自动发现的异常与改善机会卡片，支持展开分析证据、
/// 查看处理状态、转入智能问答分析以及暂时忽略。
/// </summary>
public partial class AssistantDiscoveryViewModel : ObservableObject
{
    private readonly AssistantMonitoringService? _monitoring;
    private readonly DeviceRepository? _devices;
    private readonly Func<DateTime> _clock;
    private readonly Func<IReadOnlyList<AnomalyEvent>>? _eventsProvider;
    private readonly Action<AnomalyEvent>? _ignoreHandler;

    public AssistantDiscoveryViewModel(
        AssistantMonitoringService? monitoring = null,
        DeviceRepository? devices = null,
        Func<DateTime>? clock = null,
        Func<IReadOnlyList<AnomalyEvent>>? eventsProvider = null,
        Action<AnomalyEvent>? ignoreHandler = null)
    {
        _monitoring = monitoring;
        _devices = devices;
        _clock = clock ?? (() => DateTime.Now);
        _eventsProvider = eventsProvider;
        _ignoreHandler = ignoreHandler;
        if (monitoring != null)
        {
            monitoring.EventDetected += OnMonitoringEvent;
            monitoring.EventsChanged += OnMonitoringChanged;
        }

        Refresh();
    }

    public ObservableCollection<AssistantDiscoveryCard> Cards { get; } = [];

    /// <summary>由主问答视图注入：点击“分析原因”时切换到智能问答并发送问题。</summary>
    public Func<string, Task>? AskHandler { get; set; }

    [ObservableProperty]
    private string _summaryText = "";

    [ObservableProperty]
    private string _lastUpdatedText = "";

    [ObservableProperty]
    private bool _isMonitoringEnabled = true;

    public bool IsEmpty => Cards.Count == 0;

    public bool HasCards => Cards.Count > 0;

    public bool ShowDisabledHint => !IsMonitoringEnabled && _monitoring != null;

    [RelayCommand]
    public void Refresh()
    {
        var events = _eventsProvider != null
            ? _eventsProvider()
            : _monitoring?.GetRecentEvents(50) ?? [];
        var devices = _devices?.GetDevicesSnapshot();
        IReadOnlyDictionary<string, DeviceRuntime>? runtimes = _devices?.RuntimeMap;
        var now = _clock();
        var built = AssistantDiscoveryBuilder.Build(events, devices, runtimes, now);
        Cards.Clear();
        foreach (var card in built)
            Cards.Add(card);
        IsMonitoringEnabled = _monitoring?.IsEnabled ?? true;
        var high = Cards.Count(card => card.Severity == AssistantDiscoverySeverity.High);
        var medium = Cards.Count(card => card.Severity == AssistantDiscoverySeverity.Medium);
        var low = Cards.Count(card => card.Severity == AssistantDiscoverySeverity.Low);
        var suggestion = Cards.Count(card => card.Severity == AssistantDiscoverySeverity.Suggestion);
        SummaryText = AssistantUiVocabulary.FormatDiscoverySummary(Cards.Count, high, medium, low, suggestion);
        LastUpdatedText = string.Format(System.Globalization.CultureInfo.InvariantCulture,
            AssistantUiVocabulary.DiscoveryLastUpdatedFormat, now);
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasCards));
        OnPropertyChanged(nameof(ShowDisabledHint));
    }

    [RelayCommand]
    private static void ToggleExpand(AssistantDiscoveryCard? card)
    {
        if (card != null)
            card.IsExpanded = !card.IsExpanded;
    }

    [RelayCommand]
    private async Task AnalyzeAsync(AssistantDiscoveryCard? card)
    {
        if (card is null || !card.CanAnalyze)
            return;
        card.SetStatus(AssistantDiscoveryStatus.Analyzed);
        var handler = AskHandler;
        if (handler == null)
            return;
        card.IsBusy = true;
        try
        {
            await handler(card.ActionQuestion).ConfigureAwait(true);
        }
        finally
        {
            card.IsBusy = false;
        }
    }

    [RelayCommand]
    private void Ignore(AssistantDiscoveryCard? card)
    {
        if (card is null || !card.CanIgnore)
            return;
        if (_ignoreHandler != null && card.Source != null)
            _ignoreHandler(card.Source);
        else if (_monitoring != null && card.Source != null)
            _monitoring.Ignore(card.Source, _clock());
        card.SetStatus(AssistantDiscoveryStatus.Ignored);
    }

    private void OnMonitoringEvent(AnomalyEvent evt) => RunOnUi(Refresh);

    private void OnMonitoringChanged() => RunOnUi(Refresh);

    private static void RunOnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(action);
            return;
        }

        action();
    }
}
