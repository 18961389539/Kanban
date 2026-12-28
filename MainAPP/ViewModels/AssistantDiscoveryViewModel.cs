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
    private readonly IAssistantActionService? _actions;
    private readonly FaultExperienceService? _faultExperience;
    private readonly Func<string, bool>? _recoveryChecker;

    public AssistantDiscoveryViewModel(
        AssistantMonitoringService? monitoring = null,
        DeviceRepository? devices = null,
        Func<DateTime>? clock = null,
        Func<IReadOnlyList<AnomalyEvent>>? eventsProvider = null,
        Action<AnomalyEvent>? ignoreHandler = null,
        IAssistantActionService? actions = null,
        FaultExperienceService? faultExperience = null,
        Func<string, bool>? recoveryChecker = null)
    {
        _monitoring = monitoring;
        _devices = devices;
        _clock = clock ?? (() => DateTime.Now);
        _eventsProvider = eventsProvider;
        _ignoreHandler = ignoreHandler;
        _actions = actions;
        _faultExperience = faultExperience;
        _recoveryChecker = recoveryChecker;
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
    private void EvaluateEvidence(AssistantDiscoveryCard? card)
    {
        if (card is null || card.IsIgnored || card.IsClosed)
            return;
        if (!card.IsEvidenceSufficient)
        {
            card.SetStatus(AssistantDiscoveryStatus.NeedMoreInfo);
            card.WorkflowNote = "证据不足，请补充现场现象、报警代码或最近操作记录。";
            return;
        }

        card.SetStatus(AssistantDiscoveryStatus.Analyzed);
        card.WorkflowNote = card.HasExplanation
            ? $"已生成排查建议：{card.Explanation}"
            : "证据充分，已生成排查建议，请人工确认并创建处理任务。";
    }

    [RelayCommand]
    private void CreateTask(AssistantDiscoveryCard? card)
    {
        if (card is null || !card.CanCreateTask)
            return;
        var now = _clock();
        if (_faultExperience != null && string.IsNullOrWhiteSpace(card.LinkedCaseId))
        {
            var report = _faultExperience.Analyze(now, card.DeviceName, null, card.DeviceName);
            if (report.Case != null)
                card.LinkedCaseId = report.Case.CaseId;
        }

        if (string.IsNullOrWhiteSpace(card.LinkedTaskId))
        {
            var suffix = card.Id.Length > 6 ? card.Id[^6..] : card.Id;
            card.LinkedTaskId = $"TASK-{now:yyyyMMddHHmm}-{suffix}";
        }

        card.SetStatus(AssistantDiscoveryStatus.TaskCreated);
        card.WorkflowNote = $"已确认并创建任务 {card.LinkedTaskId}，等待维修人员处理。";
    }

    [RelayCommand]
    private void RecordRepair(AssistantDiscoveryCard? card)
    {
        if (card is null || !card.CanRecordRepair)
            return;
        var actionText = string.IsNullOrWhiteSpace(card.RepairSummary)
            ? (card.HasExplanation ? card.Explanation : $"现场排查处理：{card.Title}")
            : card.RepairSummary.Trim();

        if (_faultExperience != null && !string.IsNullOrWhiteSpace(card.LinkedCaseId))
        {
            _faultExperience.RecordRepairAction(
                card.LinkedCaseId,
                card.DeviceName,
                card.DeviceName,
                actionText,
                "现场工程师",
                null,
                null,
                UserRole.Engineer,
                _clock());
        }

        card.RepairSummary = actionText;
        card.SetStatus(AssistantDiscoveryStatus.Repairing);
        card.WorkflowNote = $"维修处理中：{actionText}";
    }

    [RelayCommand]
    private void VerifyRecovery(AssistantDiscoveryCard? card)
    {
        if (card is null || !card.CanVerifyRecovery)
            return;

        var recovered = CheckDeviceRecovered(card.DeviceId);
        if (!recovered)
        {
            card.SetStatus(AssistantDiscoveryStatus.Repairing);
            card.WorkflowNote = "自动检查未恢复：设备尚未恢复正常运行，请继续排查处理。";
            return;
        }

        card.SetStatus(AssistantDiscoveryStatus.Recovered);
        card.WorkflowNote = "自动检查已恢复：设备运行正常，请人工复核关闭并积累维修经验。";
    }

    [RelayCommand]
    private void CloseAndAccumulate(AssistantDiscoveryCard? card)
    {
        if (card is null || !card.CanCloseAndAccumulate)
            return;

        var solution = string.IsNullOrWhiteSpace(card.RepairSummary) ? card.Explanation : card.RepairSummary;
        var cause = string.IsNullOrWhiteSpace(card.Title) ? card.Summary : card.Title;
        if (_faultExperience != null && !string.IsNullOrWhiteSpace(card.LinkedCaseId))
        {
            _faultExperience.RecordRepairResult(
                card.LinkedCaseId,
                card.DeviceName,
                card.DeviceName,
                cause,
                solution,
                recoveryVerified: true,
                downtimeMinutes: null,
                notes: card.WorkflowNote,
                role: UserRole.Engineer,
                now: _clock());
        }

        card.SetStatus(AssistantDiscoveryStatus.Closed);
        card.WorkflowNote = "事件已人工复核关闭，并已积累至历史维修经验。";
    }

    private bool CheckDeviceRecovered(string deviceId)
    {
        if (_recoveryChecker != null)
            return _recoveryChecker(deviceId);
        if (_devices != null && _devices.RuntimeMap.TryGetValue(deviceId, out var runtime))
            return runtime.StatusWord == (int)DeviceStatus.Running;
        return false;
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
