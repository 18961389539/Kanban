using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanban.Collector.Core.Services;
using MainAPP.Models;
using MainAPP.Resources;
using MainAPP.Services;
using OxyPlot;

namespace MainAPP.ViewModels;

public sealed partial class AssistantTurn : ObservableObject
{
    public AssistantTurn(bool isUser, string text)
    {
        IsUser = isUser;
        Text = text;
        Time = DateTime.Now.ToString("HH:mm");
    }

    public bool IsUser { get; }

    /// <summary>该条发言的时刻（HH:mm），仅用于气泡头部的轻量时间戳。</summary>
    public string Time { get; }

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

    public bool HasNotice => Notice.Length > 0;

    public bool HasQueryTrace => QueryTrace.Length > 0;

    public bool HasChart => Chart != null;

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
    private CancellationTokenSource? _sendCancellation;
    private string? _lastQuestion;
    private AssistantTurn? _failedTurn;
    private readonly List<string> _queriedTools = [];

    public AssistantViewModel(
        ILocalLlamaChatClient chat,
        AssistantContextStore context,
        IAssistantQuestionTally? questions = null,
        IAssistantToolBroker? tools = null,
        AppSettings? settings = null,
        INavigationService? navigation = null)
    {
        _context = context;
        _conversation = new AssistantConversation(chat, tools);
        _questions = questions;
        _settings = settings;
        _navigation = navigation;
        Messages.CollectionChanged += OnMessagesChanged;
        RefreshContext();
    }

    public ObservableCollection<AssistantTurn> Messages { get; } = new();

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
        Messages.Clear();
        _conversation.Clear();
        _lastQuestion = null;
        _failedTurn = null;
        _queriedTools.Clear();
        HasError = false;
        RequiresSettings = false;
        IsReplying = false;
        Status = "";
        Draft = "";
        RefreshContext();
    }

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

    private async Task ExecuteAskAsync(string question)
    {
        _lastQuestion = question;
        _failedTurn = null;
        _queriedTools.Clear();
        HasError = false;
        RequiresSettings = false;
        var context = _context.Capture();
        ApplyContext(context);
        IsBusy = true;
        IsReplying = false;
        Status = Strings.Assistant_Preparing;
        AssistantTurn? reply = null;
        var toolsUsed = new List<string>();
        var committed = false;
        var cancellation = new CancellationTokenSource();
        _sendCancellation = cancellation;
        try
        {
            var endpoint = ResolveEndpoint();
            await _conversation.AskAsync(
                endpoint,
                question,
                ContextLine,
                context.DeviceName,
                step => reply = Apply(reply, step),
                toolsUsed,
                cancellation.Token).ConfigureAwait(true);
            Status = "";
            committed = true;
            _lastQuestion = null;
            Audit(context, toolsUsed, succeeded: true);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (reply == null || reply.Text.Length == 0)
                DropEmptyReply(reply);
            Status = Strings.Assistant_Stopped;
            _lastQuestion = null;
            Audit(context, toolsUsed, succeeded: false);
        }
        catch (InvalidOperationException ex) when (string.Equals(ex.Message, Strings.Assistant_RemoteNotConfigured, StringComparison.Ordinal))
        {
            DropEmptyReply(reply);
            _failedTurn = reply;
            Status = Strings.Assistant_RemoteNotConfigured;
            HasError = true;
            RequiresSettings = true;
            Audit(context, toolsUsed, succeeded: false);
        }
        catch (Exception ex)
        {
            DropEmptyReply(reply);
            _failedTurn = reply;
            Status = string.Format(Strings.Assistant_Failed, ex.Message);
            HasError = true;
            Audit(context, toolsUsed, succeeded: false);
        }
        finally
        {
            if (!committed)
                _conversation.Remember(question, ContextLine, reply?.Text);
            if (ReferenceEquals(_sendCancellation, cancellation))
                _sendCancellation = null;
            cancellation.Dispose();
            IsReplying = false;
            IsBusy = false;
        }
    }

    /// <summary>
    /// 解析远程模型端点。未启用或地址非法时直接报错提示去设置里配置——不做本地模型兜底。
    /// </summary>
    private LlmEndpoint ResolveEndpoint()
    {
        var aiModel = _settings?.AiModel;
        if (aiModel is { IsUsable: true })
        {
            return new LlmEndpoint(
                new Uri(aiModel.EndpointUrl.Trim()),
                string.IsNullOrWhiteSpace(aiModel.ApiKey) ? null : aiModel.ApiKey.Trim(),
                string.IsNullOrWhiteSpace(aiModel.ModelName) ? null : aiModel.ModelName.Trim(),
                AssistantPrompt.RemoteContextTokens,
                aiModel.EffectiveReasoningEffort);
        }

        throw new InvalidOperationException(Strings.Assistant_RemoteNotConfigured);
    }

    private AssistantTurn? Apply(AssistantTurn? reply, AssistantStreamEvent step)
    {
        switch (step.Kind)
        {
            case AssistantStreamKind.Answering:
                Status = Strings.Assistant_Answering;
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

    /// <summary>工具名转成面板上的简短显示名（取工具目录里的中文主题词，缺失回退原名）。</summary>
    private static string ToolTitle(string name)
        => AssistantToolCatalog.All.FirstOrDefault(tool => tool.Name == name)?.Title ?? name;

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

    private static void Audit(AssistantPromptContext context, IReadOnlyList<string> tools, bool succeeded)
    {
        var detail = $"device={context.DeviceName ?? ""}; from={context.From:yyyy-MM-dd HH:mm}; to={context.To:yyyy-MM-dd HH:mm}; tools={string.Join(",", tools)}";
        AuditLog.Record("Assistant.Ask", "Page", context.PageKey, succeeded, detail);
    }
}
