using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Models;
using MainAPP.Resources;
using MainAPP.Services;
using OxyPlot;

namespace MainAPP.ViewModels;

public sealed partial class AssistantTurn : ObservableObject
{
    public AssistantTurn(bool isUser, string text, string? time = null)
    {
        IsUser = isUser;
        Text = text;
        Time = string.IsNullOrWhiteSpace(time) ? DateTime.Now.ToString("HH:mm") : time;
    }

    public bool IsUser { get; }

    /// <summary>该条发言的时刻（HH:mm），仅用于气泡头部的轻量时间戳。</summary>
    public string Time { get; }

    /// <summary>本条回答对应的问题（用于反馈、导出与创建跟踪任务）。</summary>
    public string Question { get; set; } = "";

    [ObservableProperty]
    private string _text = "";

    [ObservableProperty]
    private string _notice = "";

    /// <summary>本条回答查过的数据项（如"已查询：产量"），用于在气泡底部展示查询轨迹。</summary>
    [ObservableProperty]
    private string _queryTrace = "";

    /// <summary>回答气泡里附带的图表（由 render_chart 工具产出，没有则为空）。</summary>
    [ObservableProperty]
    private PlotModel? _chart;

    /// <summary>回答下的可执行操作按钮（P1-08 17.1）。</summary>
    public ObservableCollection<AssistantAnswerAction> Actions { get; } = [];

    /// <summary>本次回答实际执行的工具记录（查看原始数据 / 导出报告）。</summary>
    public List<AssistantToolRecord> ToolRecords { get; } = [];

    /// <summary>本次回答的结构化证据（查看趋势图 / 反馈）。</summary>
    public List<AssistantEvidence> Evidence { get; } = [];

    public DateTime QueriedAt { get; set; } = DateTime.Now;

    public bool HasNotice => Notice.Length > 0;

    public bool HasQueryTrace => QueryTrace.Length > 0;

    public bool HasChart => Chart != null;

    public bool HasActions => Actions.Count > 0;

    partial void OnNoticeChanged(string value) => OnPropertyChanged(nameof(HasNotice));

    partial void OnQueryTraceChanged(string value) => OnPropertyChanged(nameof(HasQueryTrace));

    partial void OnChartChanged(PlotModel? value) => OnPropertyChanged(nameof(HasChart));
}

/// <summary>
/// AI问答页。问答只走设置里配置的远程 OpenAI 兼容模型服务（无本地兜底）；
/// 未配置或地址非法时给出提示，不下载、不拉起任何本地模型。
/// </summary>
public partial class AssistantViewModel : ObservableObject
{
    private readonly AssistantContextStore _context;
    private readonly AssistantConversation _conversation;
    private readonly IAssistantQuestionTally? _questions;
    private readonly AppSettings? _settings;
    private readonly INavigationService? _navigation;
    private readonly IAssistantQueryEngine? _localQuery;
    private readonly AssistantModelRouter _router;
    private readonly AssistantExecutionMetrics? _metrics;
    private readonly AssistantReportService? _reportService;
    private readonly AssistantFeedbackStore? _feedback;
    private readonly IAssistantActionService? _actions;
    private readonly UserSession? _userSession;
    private readonly AssistantSessionStore? _sessionStore;
    private readonly Func<DateTime> _clock;
    private readonly string _exportDirectory;
    private readonly AssistantProgressTracker _progress = new();
    private CancellationTokenSource? _sendCancellation;
    private string? _lastQuestion;
    private AssistantTurn? _failedTurn;
    private readonly List<string> _queriedTools = [];
    private string? _currentSessionId;

    public AssistantViewModel(
        ILocalLlamaChatClient chat,
        AssistantContextStore context,
        IAssistantQuestionTally? questions = null,
        IAssistantToolBroker? tools = null,
        AppSettings? settings = null,
        INavigationService? navigation = null,
        AssistantMemoryService? memory = null,
        IAssistantQueryEngine? localQuery = null,
        AssistantModelRouter? router = null,
        AssistantExecutionMetrics? metrics = null,
        AssistantQueryCache? cache = null,
        AssistantDiscoveryViewModel? discovery = null,
        AssistantDiagnosisViewModel? diagnosis = null,
        AssistantReportViewModel? reports = null,
        AssistantKnowledgeViewModel? knowledge = null,
        AssistantReportService? reportService = null,
        AssistantFeedbackStore? feedback = null,
        IAssistantActionService? actions = null,
        UserSession? userSession = null,
        Func<DateTime>? clock = null,
        string? exportDirectory = null,
        AssistantSessionStore? sessionStore = null)
    {
        _context = context;
        _router = router ?? new AssistantModelRouter();
        _metrics = metrics;
        _localQuery = localQuery;
        _conversation = new AssistantConversation(chat, tools, memory, router: _router, cache: cache, metrics: metrics);
        _questions = questions;
        _settings = settings;
        _navigation = navigation;
        _reportService = reportService;
        _feedback = feedback;
        _actions = actions;
        _userSession = userSession;
        _sessionStore = sessionStore;
        _clock = clock ?? (() => DateTime.Now);
        _exportDirectory = exportDirectory ?? AssistantReportExporter.DefaultDirectory();
        Discovery = discovery ?? new AssistantDiscoveryViewModel();
        Diagnosis = diagnosis ?? new AssistantDiagnosisViewModel();
        Reports = reports ?? new AssistantReportViewModel();
        Knowledge = knowledge ?? new AssistantKnowledgeViewModel();
        Discovery.AskHandler = SwitchToChatAndAskAsync;
        Messages.CollectionChanged += OnMessagesChanged;
        RefreshContext();
        LoadSessionsOnStartup();
    }

    public ObservableCollection<AssistantTurn> Messages { get; } = new();

    public ObservableCollection<AssistantSessionSummary> Sessions { get; } = new();

    public ObservableCollection<string> FollowUpSuggestions { get; } = new();

    public bool HasFollowUpSuggestions => FollowUpSuggestions.Count > 0;

    [ObservableProperty]
    private string _healthSummaryText = "";

    [ObservableProperty]
    private AssistantSessionSummary? _currentSession;

    public bool HasSessions => Sessions.Count > 0;

    /// <summary>五个功能区域（P1-08）：智能问答 / 主动发现 / 故障诊断 / 分析报告 / 设备知识库。</summary>
    public AssistantDiscoveryViewModel Discovery { get; }

    public AssistantDiagnosisViewModel Diagnosis { get; }

    public AssistantReportViewModel Reports { get; }

    public AssistantKnowledgeViewModel Knowledge { get; }

    [ObservableProperty]
    private int _selectedTabIndex;

    /// <summary>分析执行过程：工具查询逐条标记完成，模型生成时显示进行中。</summary>
    public ObservableCollection<AssistantProgressStep> ProgressSteps { get; } = [];

    public bool HasProgressSteps => ProgressSteps.Count > 0;

    [ObservableProperty]
    private bool _showProgress;

    [ObservableProperty]
    private string _detailTitle = "";

    [ObservableProperty]
    private string _detailText = "";

    [ObservableProperty]
    private PlotModel? _detailChart;

    public bool HasDetail => DetailText.Length > 0 || DetailChart != null;

    [ObservableProperty]
    private string _draft = "";

    [ObservableProperty]
    private string _status = "";

    [ObservableProperty]
    private string _contextLine = "";

    /// <summary>上下文栏三枚芯片的显示文案（来源页 / 设备 / 查询时间）。</summary>
    [ObservableProperty]
    private string _contextPageChip = "";

    [ObservableProperty]
    private string _contextDeviceChip = "";

    [ObservableProperty]
    private string _contextRangeChip = "";

    [ObservableProperty]
    private bool _hasDeviceContext;

    [ObservableProperty]
    private bool _hasRangeContext;

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>助手已开始吐出正文（用于把"思考中"占位气泡切换为真实回答气泡）。</summary>
    [ObservableProperty]
    private bool _isReplying;

    /// <summary>最近一次提问失败（Status 此时承载错误文案，界面改为红色错误条呈现）。</summary>
    [ObservableProperty]
    private bool _hasError;

    /// <summary>失败原因是尚未配置远程模型服务——界面提供"去设置"入口。</summary>
    [ObservableProperty]
    private bool _requiresSettings;

    public bool IsEmpty => Messages.Count == 0;

    public bool IsThinking => IsBusy && !IsReplying;

    public bool ShowRetry => HasError && !RequiresSettings;

    public void RefreshContext() => ApplyContext(_context.Capture());

    /// <summary>把当前上下文同时落到提示词用的整串（ContextLine）与界面三枚芯片。</summary>
    private void ApplyContext(AssistantPromptContext context)
    {
        var page = string.Format(Strings.Assistant_ContextPage, context.PageName);
        var device = string.IsNullOrWhiteSpace(context.DeviceName)
            ? Strings.Assistant_ContextDeviceNone
            : string.Format(Strings.Assistant_ContextDevice, context.DeviceName);
        var range = context.From is DateTime from && context.To is DateTime to
            ? string.Format(Strings.Assistant_ContextRange, from.ToString("yyyy-MM-dd HH:mm"), to.ToString("yyyy-MM-dd HH:mm"))
            : Strings.Assistant_ContextRangeNone;
        ContextPageChip = page;
        ContextDeviceChip = device;
        ContextRangeChip = range;
        HasDeviceContext = !string.IsNullOrWhiteSpace(context.DeviceName);
        HasRangeContext = context.From is DateTime && context.To is DateTime;
        ContextLine = $"{page}    {device}    {range}";
    }

    [RelayCommand(CanExecute = nameof(CanAskPreset))]
    private Task CompareAsync() => SendPresetAsync(Strings.Assistant_CompareQuestion);

    [RelayCommand(CanExecute = nameof(CanAskPreset))]
    private Task HandoverAsync() => SendPresetAsync(Strings.Assistant_HandoverQuestion);

    [RelayCommand(CanExecute = nameof(CanAskPreset))]
    private Task LagAsync() => SendPresetAsync(Strings.Assistant_LagQuestion);

    [RelayCommand(CanExecute = nameof(CanAskPreset))]
    private Task YesterdayAsync() => SendPresetAsync(Strings.Assistant_YesterdayQuestion);

    [RelayCommand(CanExecute = nameof(CanAskPreset))]
    private Task OrderBehindAsync() => SendPresetAsync(Strings.Assistant_OrderBehindQuestion);

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop() => _sendCancellation?.Cancel();

    /// <summary>供主动异常提醒的「分析原因」入口调用：把问题填入输入框并发送。</summary>
    public async Task AskQuestionAsync(string question)
    {
        if (IsBusy || string.IsNullOrWhiteSpace(question))
            return;
        Draft = question.Trim();
        await SendAsync().ConfigureAwait(true);
    }

    /// <summary>主动发现卡片「分析原因」：切回智能问答并发送问题。</summary>
    private async Task SwitchToChatAndAskAsync(string question)
    {
        SelectedTabIndex = 0;
        await AskQuestionAsync(question).ConfigureAwait(true);
    }

    [RelayCommand]
    private void HideProgress() => ShowProgress = false;

    [RelayCommand]
    private void CloseDetail()
    {
        DetailTitle = "";
        DetailText = "";
        DetailChart = null;
    }

    /// <summary>回答下方操作按钮的统一下发（P1-08 17.1）。</summary>
    [RelayCommand]
    private async Task RunAnswerActionAsync(AssistantAnswerAction? action)
    {
        if (action?.Turn is not { } turn)
            return;
        var now = _clock();
        var device = _context.Capture().DeviceName;
        switch (action.Kind)
        {
            case AssistantAnswerActionKind.ViewRawData:
            {
                var text = AssistantRawDataFormatter.Format(turn.ToolRecords, turn.QueriedAt);
                ShowDetail(AssistantUiVocabulary.RawDataTitle,
                    string.IsNullOrWhiteSpace(text) ? AssistantUiVocabulary.RawDataEmpty : text, null);
                break;
            }
            case AssistantAnswerActionKind.ViewTrendChart:
            {
                var chart = AssistantTrendBuilder.Build(turn.Evidence);
                ShowDetail(AssistantUiVocabulary.TrendChartTitle,
                    chart == null ? AssistantUiVocabulary.TrendChartEmpty : AssistantUiVocabulary.TrendChartShown, chart);
                break;
            }
            case AssistantAnswerActionKind.OpenAlarmCenter:
                _navigation?.Navigate(NavigationPageCatalog.AlarmCenter.Key);
                Status = AssistantUiVocabulary.OpenAlarmCenterDone;
                break;
            case AssistantAnswerActionKind.OpenDeviceDetail:
                _navigation?.Navigate(NavigationPageCatalog.DeviceDetail.Key);
                Status = AssistantUiVocabulary.OpenDeviceDetailDone;
                break;
            case AssistantAnswerActionKind.ComparePreviousShift:
                SelectedTabIndex = 0;
                await AskQuestionAsync(AssistantUiVocabulary.ComparePreviousShiftQuestion).ConfigureAwait(true);
                break;
            case AssistantAnswerActionKind.ExportReport:
            {
                var raw = AssistantRawDataFormatter.Format(turn.ToolRecords, turn.QueriedAt);
                try
                {
                    var path = AssistantReportExporter.ExportAnalysis(_exportDirectory,
                        AssistantUiVocabulary.ExportAnalysisTitle, turn.Question, turn.Text, raw, now);
                    Status = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ExportSucceeded, path);
                    Reports.RefreshSaved();
                }
                catch (Exception ex)
                {
                    if (ex is not (AssistantUserException or TimeoutException))
                        Serilog.Log.Error(ex, "Assistant export failed");
                    Status = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ExportFailed, UserFacingError(ex));
                }

                break;
            }
            case AssistantAnswerActionKind.CreateFollowUpTask:
            {
                if (_actions == null)
                {
                    Status = AssistantUiVocabulary.TrackingTaskUnavailable;
                    break;
                }

                var title = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.TrackingTaskTitle, TrimTitle(turn.Question));
                var args = new Dictionary<string, string>
                {
                    ["title"] = title,
                    ["description"] = TrimDescription(turn.Text),
                };
                if (!string.IsNullOrWhiteSpace(device))
                    args["device"] = device;
                try
                {
                    var result = _actions.Execute(
                        AssistantActionPolicy.ToolCreateFollowupTask,
                        JsonSerializer.Serialize(args),
                        now,
                        device,
                        _userSession?.CurrentRole ?? UserRole.Operator,
                        CancellationToken.None);
                    Status = result.Outcome is AssistantActionOutcome.Executed or AssistantActionOutcome.Duplicate
                        ? string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.TrackingTaskCreated, result.Message)
                        : string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.TrackingTaskFailed, result.Message);
                }
                catch (Exception ex)
                {
                    if (ex is not (AssistantUserException or TimeoutException))
                        Serilog.Log.Error(ex, "Assistant follow-up task failed");
                    Status = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.TrackingTaskFailed, UserFacingError(ex));
                }

                break;
            }
            case AssistantAnswerActionKind.MarkCorrect:
            case AssistantAnswerActionKind.MarkWrong:
            {
                var correct = action.Kind == AssistantAnswerActionKind.MarkCorrect;
                _feedback?.Save(turn.Question, turn.Text, correct, device, now);
                ApplyFeedback(turn, correct);
                Status = correct ? AssistantUiVocabulary.MarkedCorrect : AssistantUiVocabulary.MarkedWrong;
                break;
            }
        }
    }

    private void ShowDetail(string title, string text, PlotModel? chart)
    {
        if (HasDetail && DetailTitle == title)
        {
            CloseDetail();
            return;
        }

        DetailTitle = title;
        DetailText = text;
        DetailChart = chart;
    }

    private void ApplyFeedback(AssistantTurn turn, bool correct)
    {
        foreach (var item in turn.Actions)
        {
            if (!item.IsFeedback)
                continue;
            var selected = item.Kind == (correct ? AssistantAnswerActionKind.MarkCorrect : AssistantAnswerActionKind.MarkWrong);
            item.IsSelected = selected;
            item.StateText = selected
                ? (correct ? AssistantUiVocabulary.MarkedCorrectShort : AssistantUiVocabulary.MarkedWrongShort)
                : "";
        }
    }

    private static string TrimTitle(string? question)
    {
        var text = (question ?? "").Trim();
        const int max = 90;
        return text.Length <= max ? text : text[..max] + "…";
    }

    private static string TrimDescription(string? answer)
    {
        var text = (answer ?? "").Trim();
        const int max = 600;
        return text.Length <= max ? text : text[..max] + "…";
    }

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        var question = Draft.Trim();
        Draft = "";
        _questions?.Record(question);
        Messages.Add(new AssistantTurn(true, question));
        await ExecuteAskAsync(question).ConfigureAwait(true);
    }

    /// <summary>重试最近一次失败的提问（不重复追加用户气泡，失败残留的半截回答会先移除）。</summary>
    [RelayCommand(CanExecute = nameof(CanRetry))]
    private async Task RetryAsync()
    {
        if (_lastQuestion is not { } question)
            return;
        if (_failedTurn is not null)
            Messages.Remove(_failedTurn);
        await ExecuteAskAsync(question).ConfigureAwait(true);
    }

    /// <summary>错误条上的"去设置"入口：跳到系统设置页配置远程模型服务。</summary>
    [RelayCommand]
    private void GoToSettings() => _navigation?.Navigate(NavigationPageCatalog.Settings.Key);

    /// <summary>清空当前对话（同时清掉多轮上下文），忙碌中不可用。</summary>
    [RelayCommand(CanExecute = nameof(CanClear))]
    private void Clear()
    {
        ResetConversationState();
        if (_sessionStore != null && _currentSessionId != null)
        {
            _sessionStore.SaveSessionState(
                _currentSessionId,
                CurrentSession?.Title ?? "新对话",
                _context.Capture().DeviceName,
                [],
                [],
                _clock());
            RefreshSessionsList();
        }
    }

    [RelayCommand(CanExecute = nameof(CanManageSessions))]
    private void NewSession()
    {
        if (IsBusy)
            return;
        ResetConversationState();
        _currentSessionId = null;
        CurrentSession = null;
    }

    [RelayCommand(CanExecute = nameof(CanManageSessions))]
    private void SelectSession(AssistantSessionSummary? session)
    {
        if (IsBusy || session is null || _sessionStore is null)
            return;
        var data = _sessionStore.LoadSession(session.Id);
        if (data is null)
            return;

        ResetConversationState();
        _currentSessionId = data.Summary.Id;
        CurrentSession = data.Summary;
        foreach (var item in data.Turns)
        {
            var turn = new AssistantTurn(item.IsUser, item.Text, item.TimeLabel)
            {
                Question = item.Question,
                Notice = item.Notice,
                QueryTrace = item.QueryTrace,
                QueriedAt = item.QueriedAt,
            };
            Messages.Add(turn);
        }

        _conversation.RestoreTranscript(data.Transcript);
    }

    [RelayCommand(CanExecute = nameof(CanManageSessions))]
    private void DeleteSession(AssistantSessionSummary? session)
    {
        if (IsBusy || session is null || _sessionStore is null)
            return;
        _sessionStore.DeleteSession(session.Id);
        if (string.Equals(_currentSessionId, session.Id, StringComparison.Ordinal))
        {
            ResetConversationState();
            _currentSessionId = null;
            CurrentSession = null;
        }
        RefreshSessionsList();
    }

    private bool CanManageSessions() => !IsBusy;

    private void ResetConversationState()
    {
        Messages.Clear();
        FollowUpSuggestions.Clear();
        OnPropertyChanged(nameof(HasFollowUpSuggestions));
        _conversation.Clear();
        _lastQuestion = null;
        _failedTurn = null;
        _queriedTools.Clear();
        _progress.Clear();
        SyncProgress();
        ShowProgress = false;
        CloseDetail();
        HasError = false;
        RequiresSettings = false;
        IsReplying = false;
        Status = "";
        Draft = "";
        RefreshContext();
    }

    private void LoadSessionsOnStartup()
    {
        if (_sessionStore is null)
            return;
        var list = _sessionStore.ListSessions();
        Sessions.Clear();
        foreach (var item in list)
            Sessions.Add(item);
        OnPropertyChanged(nameof(HasSessions));
        if (list.Count > 0)
            SelectSession(list[0]);
    }

    private void RefreshSessionsList()
    {
        if (_sessionStore is null)
            return;
        var list = _sessionStore.ListSessions();
        Sessions.Clear();
        foreach (var item in list)
            Sessions.Add(item);
        OnPropertyChanged(nameof(HasSessions));
        if (_currentSessionId != null)
            CurrentSession = Sessions.FirstOrDefault(s => string.Equals(s.Id, _currentSessionId, StringComparison.Ordinal));
    }

    private void RefreshHealthSummary()
    {
        if (_metrics is null)
            return;
        var health = _metrics.GetHealthSummary();
        if (health.TotalRequests == 0)
        {
            HealthSummaryText = "";
            return;
        }
        HealthSummaryText =
            $"请求 {health.TotalRequests} 次 · 成功率 {health.SuccessRate:P0} · 本地直答 {health.LocalBypassRate:P0} · 均耗时 {health.AverageElapsedMs:F0}ms · 缓存命中 {health.CacheHits}";
    }

    private void PersistCurrentSession(string? deviceName)
    {
        if (_sessionStore is null || Messages.Count == 0)
            return;
        var now = _clock();
        if (string.IsNullOrEmpty(_currentSessionId))
        {
            var firstUser = Messages.FirstOrDefault(m => m.IsUser)?.Text;
            var created = _sessionStore.CreateSession(firstUser, deviceName, now);
            _currentSessionId = created.Id;
        }

        var title = CurrentSession?.Title;
        if (string.IsNullOrWhiteSpace(title) || title == "新对话")
            title = Messages.FirstOrDefault(m => m.IsUser)?.Text;

        var turns = Messages.Select(m => new AssistantPersistedTurn(
            m.IsUser,
            m.Text,
            m.Time,
            m.Question,
            m.Notice,
            m.QueryTrace,
            m.QueriedAt)).ToList();
        _sessionStore.SaveSessionState(_currentSessionId, title, deviceName, turns, _conversation.ExportTranscript(), now);
        RefreshSessionsList();
    }

    /// <summary>重新生成指定助手回答。</summary>
    [RelayCommand(CanExecute = nameof(CanRegenerate))]
    private async Task RegenerateAsync(AssistantTurn? turn)
    {
        if (IsBusy || turn is null || turn.IsUser || string.IsNullOrWhiteSpace(turn.Question))
            return;
        var question = turn.Question;
        var index = Messages.IndexOf(turn);
        if (index >= 0)
            Messages.RemoveAt(index);
        await ExecuteAskAsync(question).ConfigureAwait(true);
    }

    private bool CanRegenerate(AssistantTurn? turn)
        => !IsBusy && turn is { IsUser: false } && !string.IsNullOrWhiteSpace(turn.Question);

    /// <summary>点击推荐追问芯片。</summary>
    [RelayCommand(CanExecute = nameof(CanAskPreset))]
    private Task AskFollowUpAsync(string? question)
        => string.IsNullOrWhiteSpace(question) ? Task.CompletedTask : AskQuestionAsync(question);

    /// <summary>复制一条回答到剪贴板（助手气泡 hover 出现的按钮）。</summary>
    [RelayCommand]
    private static void Copy(AssistantTurn? turn)
    {
        if (turn is null || string.IsNullOrEmpty(turn.Text))
            return;
        try
        {
            Clipboard.SetText(turn.Text);
        }
        catch (Exception)
        {
            // 剪贴板被其他进程占用等系统级失败：忽略，不打断问答
        }
    }

    /// <summary>
    /// 只有已本地化的用户可见异常才把 Message 显示到状态行；其余（OS/网络/内部异常）显示通用提示并记日志，
    /// 避免中文异常消息穿透到非中文界面。
    /// </summary>
    private static string UserFacingError(Exception ex)
        => ex is AssistantUserException or TimeoutException
            ? ex.Message
            : Strings.Assistant_Error_Unexpected;

    private async Task ExecuteAskAsync(string question)
    {
        _lastQuestion = question;
        _failedTurn = null;
        _queriedTools.Clear();
        FollowUpSuggestions.Clear();
        OnPropertyChanged(nameof(HasFollowUpSuggestions));
        HasError = false;
        RequiresSettings = false;
        var context = _context.Capture();
        ApplyContext(context);
        IsBusy = true;
        IsReplying = false;
        Status = Strings.Assistant_Preparing;
        ShowProgress = true;
        CloseDetail();
        SyncProgress();
        _progress.Clear();
        SyncProgress();
        AssistantTurn? reply = null;
        var toolsUsed = new List<string>();
        var toolRecords = new List<AssistantToolRecord>();
        var evidence = new List<AssistantEvidence>();
        var committed = false;
        var cancellation = new CancellationTokenSource();
        var started = System.Diagnostics.Stopwatch.StartNew();
        AssistantAskAudit? askAudit = null;
        _sendCancellation = cancellation;
        var route = _router.Plan(question, _settings?.AiModel, context.DeviceName);
        try
        {
            // 简单确定性查询（如今日产量）直接走本地计算，不调用大模型。
            if (route.BypassModel && _localQuery != null)
            {
                var localAnswer = "";
                try
                {
                    localAnswer = _localQuery.Answer(DateTime.Now, question, context.DeviceName, cancellation.Token);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    localAnswer = "";
                }

                if (!string.IsNullOrWhiteSpace(localAnswer)
                    && !string.Equals(localAnswer, Strings.Assistant_Unrecognized, StringComparison.Ordinal))
                {
                    var localTool = route.LocalTool ?? "query_output";
                    toolsUsed.Add(localTool);
                    _progress.CompleteTool(localTool);
                    _progress.BeginGenerating(AssistantUiVocabulary.GeneratingAnswer);
                    SyncProgress();
                    _progress.CompleteGenerating(AssistantUiVocabulary.GeneratedAnswer);
                    SyncProgress();
                    reply = Apply(reply, new AssistantStreamEvent(AssistantStreamKind.Querying, localTool));
                    reply = Apply(reply, new AssistantStreamEvent(AssistantStreamKind.Text, localAnswer));
                    Status = "";
                    committed = true;
                    _lastQuestion = null;
                    if (reply != null)
                        FinishAnswer(question, reply, toolsUsed, toolRecords, evidence, context.DeviceName);
                    askAudit = new AssistantAskAudit(
                        Guid.NewGuid().ToString("N"),
                        AssistantModelRouter.LocalRouteName,
                        0,
                        route.MaxToolRounds,
                        0,
                        [],
                        0,
                        "pass",
                        started.ElapsedMilliseconds,
                        BypassedModel: true,
                        Route: route.RouteName,
                        Intent: route.Intent.Name,
                        Complexity: route.Complexity.Level.ToString());
                    Audit(context, toolsUsed, succeeded: true, audit: askAudit);
                    _metrics?.Record(new AssistantExecutionRecord(
                        askAudit.RequestId,
                        AssistantModelRouter.LocalRouteName,
                        route.Intent.Name,
                        route.Complexity.Level.ToString(),
                        route.RouteName,
                        BypassedModel: true,
                        Cancelled: false,
                        TimedOut: false,
                        ElapsedMs: started.ElapsedMilliseconds,
                        Rounds: 0,
                        MaxRounds: route.MaxToolRounds,
                        ModelCalls: 0,
                        ToolCalls: 0,
                        DuplicateToolCalls: 0,
                        CacheHits: 0,
                        PromptTokens: 0,
                        CompletionTokens: 0,
                        Error: null));
                    return;
                }
            }

            var endpoint = ResolveEndpoint(route);
            askAudit = await _conversation.AskAsync(
                endpoint,
                question,
                ContextLine,
                context.DeviceName,
                step => reply = Apply(reply, step),
                toolsUsed,
                cancellation.Token,
                toolRecords,
                evidence).ConfigureAwait(true);
            _progress.CompleteGenerating(AssistantUiVocabulary.GeneratedAnswer);
            SyncProgress();
            Status = "";
            committed = true;
            _lastQuestion = null;
            if (reply != null)
                FinishAnswer(question, reply, toolsUsed, toolRecords, evidence, context.DeviceName);
            Audit(context, toolsUsed, succeeded: true, audit: askAudit);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (reply == null || reply.Text.Length == 0)
                DropEmptyReply(reply);
            else
            {
                reply.Notice = Strings.Assistant_Stopped;
                reply.Question = question;
            }
            Status = Strings.Assistant_Stopped;
            _lastQuestion = null;
            Audit(context, toolsUsed, succeeded: false, audit: askAudit, failure: "cancelled", elapsedMs: started.ElapsedMilliseconds);
        }
        catch (InvalidOperationException ex) when (string.Equals(ex.Message, Strings.Assistant_RemoteNotConfigured, StringComparison.Ordinal))
        {
            DropEmptyReply(reply);
            _failedTurn = reply;
            Status = Strings.Assistant_RemoteNotConfigured;
            HasError = true;
            RequiresSettings = true;
            Audit(context, toolsUsed, succeeded: false, failure: "not_configured", elapsedMs: started.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            DropEmptyReply(reply);
            _failedTurn = reply;
            if (ex is not (AssistantUserException or TimeoutException))
                Serilog.Log.Error(ex, "Assistant ask failed unexpectedly");
            Status = string.Format(Strings.Assistant_Failed, UserFacingError(ex));
            HasError = true;
            Audit(context, toolsUsed, succeeded: false, failure: ex.GetType().Name, elapsedMs: started.ElapsedMilliseconds);
        }
        finally
        {
            if (!committed)
            {
                _conversation.Remember(question, ContextLine, reply?.Text);
                _progress.RemoveGenerating();
                SyncProgress();
            }

            PersistCurrentSession(context.DeviceName);
            RefreshHealthSummary();

            if (ReferenceEquals(_sendCancellation, cancellation))
                _sendCancellation = null;
            cancellation.Dispose();
            IsReplying = false;
            IsBusy = false;
        }
    }

    private void SyncProgress()
    {
        ProgressSteps.Clear();
        foreach (var step in _progress.Steps)
            ProgressSteps.Add(step.Copy());
        OnPropertyChanged(nameof(HasProgressSteps));
    }

    /// <summary>回答落定后按内容与工具规划操作按钮（P1-08 17.1）。</summary>
    private void FinishAnswer(
        string question,
        AssistantTurn turn,
        IReadOnlyList<string> toolsUsed,
        IReadOnlyList<AssistantToolRecord> toolRecords,
        IReadOnlyList<AssistantEvidence> evidence,
        string? deviceName)
    {
        turn.Question = question;
        turn.QueriedAt = _clock();
        turn.ToolRecords.AddRange(toolRecords);
        turn.Evidence.AddRange(evidence);
        var kinds = AssistantAnswerActionPlanner.Plan(
            toolsUsed, turn.Text, turn.HasChart, evidence.Count, toolRecords.Count > 0, deviceName);
        turn.Actions.Clear();
        foreach (var kind in kinds)
            turn.Actions.Add(new AssistantAnswerAction(kind, AssistantUiVocabulary.ActionLabel(kind), turn));
        FollowUpSuggestions.Clear();
        foreach (var suggestion in AssistantFollowUpPlanner.Suggest(question, turn.Text, toolsUsed, deviceName))
            FollowUpSuggestions.Add(suggestion);
        OnPropertyChanged(nameof(HasFollowUpSuggestions));
        OnPropertyChanged(nameof(HasProgressSteps));
    }

    /// <summary>
    /// 解析远程模型端点。未启用或地址非法时直接报错提示去设置里配置——不做本地模型兜底。
    /// 上下文窗口与思考强度采用模型路由结果（按模型能力与问题复杂度决定）。
    /// </summary>
    private LlmEndpoint ResolveEndpoint(AssistantRoutePlan route)
    {
        var aiModel = _settings?.AiModel;
        if (aiModel is { IsUsable: true })
        {
            return new LlmEndpoint(
                new Uri(aiModel.EndpointUrl.Trim()),
                string.IsNullOrWhiteSpace(aiModel.ApiKey) ? null : aiModel.ApiKey.Trim(),
                string.IsNullOrWhiteSpace(aiModel.ModelName) ? null : aiModel.ModelName.Trim(),
                route.TokenBudget.ContextTokens,
                route.ReasoningEffort,
                LlmEndpoint.ResolveProtocol(aiModel));
        }

        throw new InvalidOperationException(Strings.Assistant_RemoteNotConfigured);
    }

    private AssistantTurn? Apply(AssistantTurn? reply, AssistantStreamEvent step)
    {
        switch (step.Kind)
        {
            case AssistantStreamKind.Answering:
                Status = Strings.Assistant_Answering;
                _progress.BeginGenerating(AssistantUiVocabulary.GeneratingAnswer);
                SyncProgress();
                break;
            case AssistantStreamKind.Progress:
                _progress.CompleteTool(step.Text ?? "");
                SyncProgress();
                break;
            case AssistantStreamKind.Querying:
                foreach (var name in (step.Text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var title = ToolTitle(name);
                    if (!_queriedTools.Contains(title))
                        _queriedTools.Add(title);
                }
                Status = _queriedTools.Count > 0
                    ? string.Format(Strings.Assistant_QueryingTools, string.Join(", ", _queriedTools))
                    : Strings.Assistant_Querying;
                break;
            case AssistantStreamKind.Text:
                IsReplying = true;
                reply ??= NewReplyTurn();
                if (!Messages.Contains(reply))
                    Messages.Add(reply);
                reply.Text += step.Text;
                break;
            case AssistantStreamKind.Chart:
                // 图表工具执行完就把图挂到当前回答气泡上；正文随后流式到达时沿用同一个气泡
                IsReplying = true;
                reply ??= NewReplyTurn();
                if (!Messages.Contains(reply))
                    Messages.Add(reply);
                reply.Chart = step.Chart;
                break;
            case AssistantStreamKind.Rewind:
                if (reply != null && step.Chars > 0 && reply.Text.Length >= step.Chars)
                {
                    reply.Text = reply.Text[..^step.Chars];
                    if (reply.Text.Length == 0 && reply.Chart == null)
                    {
                        Messages.Remove(reply);
                        reply = null;
                        IsReplying = false;
                        Status = "正在核对数据并重新生成回答…";
                    }
                }
                break;
            case AssistantStreamKind.Notice:
                if (reply != null)
                    reply.Notice = step.Text ?? "";
                break;
        }

        return reply;
    }

    private async Task SendPresetAsync(string question)
    {
        Draft = question;
        await SendAsync();
    }

    private bool CanSend() => !IsBusy && !string.IsNullOrWhiteSpace(Draft);

    private bool CanStop() => IsBusy;

    private bool CanAskPreset() => !IsBusy;

    private bool CanRetry() => !IsBusy && ShowRetry && _lastQuestion is not null;

    private bool CanClear() => Messages.Count > 0 && !IsBusy;

    partial void OnDraftChanged(string value) => SendCommand.NotifyCanExecuteChanged();

    partial void OnIsReplyingChanged(bool value) => OnPropertyChanged(nameof(IsThinking));

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(IsEmpty));
        ClearCommand.NotifyCanExecuteChanged();
    }

    /// <summary>工具名转成面板上的简短显示名（按界面语言取工具目录标题，缺失回退原名）。</summary>
    private static string ToolTitle(string name)
        => AssistantToolCatalog.DisplayTitle(name);

    partial void OnHasErrorChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowRetry));
        RetryCommand.NotifyCanExecuteChanged();
    }

    partial void OnRequiresSettingsChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowRetry));
        RetryCommand.NotifyCanExecuteChanged();
    }

    public bool CanType => !IsBusy;

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanType));
        OnPropertyChanged(nameof(IsThinking));
        SendCommand.NotifyCanExecuteChanged();
        CompareCommand.NotifyCanExecuteChanged();
        HandoverCommand.NotifyCanExecuteChanged();
        LagCommand.NotifyCanExecuteChanged();
        YesterdayCommand.NotifyCanExecuteChanged();
        OrderBehindCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
        RetryCommand.NotifyCanExecuteChanged();
        ClearCommand.NotifyCanExecuteChanged();
    }

    private void DropEmptyReply(AssistantTurn? reply)
    {
        if (reply != null && reply.Text.Length == 0 && reply.Chart == null)
            Messages.Remove(reply);
    }

    /// <summary>新建一条助手回答气泡，并把已经查过的数据项记到气泡底部。</summary>
    private AssistantTurn NewReplyTurn()
    {
        var turn = new AssistantTurn(false, "");
        if (_queriedTools.Count > 0)
            turn.QueryTrace = string.Format(Strings.Assistant_QueriedTools, string.Join(", ", _queriedTools));
        return turn;
    }

    private static void Audit(
        AssistantPromptContext context,
        IReadOnlyList<string> tools,
        bool succeeded,
        AssistantAskAudit? audit = null,
        string? failure = null,
        long elapsedMs = 0)
    {
        var detail =
            $"request_id={audit?.RequestId ?? ""}; " +
            $"elapsed_ms={audit?.ElapsedMs ?? elapsedMs}; " +
            $"model={audit?.Model ?? ""}; " +
            $"device={context.DeviceName ?? ""}; " +
            $"from={context.From:yyyy-MM-dd HH:mm}; to={context.To:yyyy-MM-dd HH:mm}; " +
            $"tools={string.Join(",", tools)}; " +
            $"tool_status={audit?.ToolResultSummary ?? "none"}; " +
            $"rounds={audit?.Rounds ?? 0}/{audit?.Budget ?? 0}; " +
            $"regenerations={audit?.Regenerations ?? 0}; " +
            $"validation={audit?.Validation ?? ""}; " +
            $"model_calls={audit?.ModelCalls ?? 0}; " +
            $"duplicate_calls={audit?.DuplicateToolCalls ?? 0}; " +
            $"cache_hits={audit?.CacheHits ?? 0}; " +
            $"prompt_tokens={audit?.PromptTokens ?? 0}; " +
            $"completion_tokens={audit?.CompletionTokens ?? 0}; " +
            $"total_tokens={audit?.TotalTokens ?? 0}; " +
            $"timed_out={audit?.TimedOut ?? false}; " +
            $"route={audit?.Route ?? ""}; " +
            $"intent={audit?.Intent ?? ""}; " +
            $"complexity={audit?.Complexity ?? ""}; " +
            $"failure={failure ?? ""}";
        AuditLog.Record("Assistant.Ask", "Page", context.PageKey, succeeded, detail);
    }
}
