using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Helpers;
using MainAPP.Resources;
using Serilog;

namespace MainAPP.Services;

/// <summary>
/// 异常提醒与解释服务：只在异常确认后调用大模型生成原因解释（8 秒超时），
/// 大模型未配置、断开或超时时立即回退到规则兜底解释，保证基础检测与提醒不受影响。
/// </summary>
public sealed class AnomalyNotificationService
{
    private readonly ILocalLlamaChatClient? _chat;
    private readonly AppSettings? _settings;
    private readonly IDialogService? _dialog;
    private readonly TimeSpan _llmTimeout;

    public AnomalyNotificationService(
        ILocalLlamaChatClient? chat = null,
        AppSettings? settings = null,
        IDialogService? dialog = null,
        TimeSpan? llmTimeout = null)
    {
        _chat = chat;
        _settings = settings;
        _dialog = dialog;
        _llmTimeout = llmTimeout ?? TimeSpan.FromSeconds(8);
    }

    /// <summary>异常提醒已生成（UI 横幅/通知服务订阅）。后台线程触发。</summary>
    public event Action<AnomalyEvent>? NotificationRaised;

    /// <summary>
    /// 为已确认的异常补充解释：大模型可用时调用一次生成，否则保留规则兜底解释。
    /// 不抛出异常，确保检测主流程不因模型问题中断。
    /// </summary>
    public async Task<AnomalyEvent> ExplainAsync(AnomalyEvent evt, CancellationToken cancellationToken = default)
    {
        if (evt.UsedLlm && !string.IsNullOrWhiteSpace(evt.Explanation))
            return evt;
        var endpoint = ResolveEndpoint();
        if (endpoint is null || _chat is null)
            return WithFallback(evt);

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_llmTimeout);
            var user = AssistantMonitoringVocabulary.Format(
                AssistantMonitoringVocabulary.ExplainUserTemplate,
                evt.DeviceName,
                AssistantMonitoringVocabulary.RuleName(evt.Rule),
                AssistantMonitoringVocabulary.FormatSummary(evt),
                AssistantMonitoringVocabulary.FormatMetrics(evt),
                string.Join(AssistantMonitoringVocabulary.ExplainSeparator, evt.Evidence));
            var text = await _chat.CompleteAsync(
                endpoint.Value,
                AssistantMonitoringVocabulary.ExplainSystemPrompt,
                user,
                timeout.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text))
                return WithFallback(evt);
            return evt with { Explanation = text.Trim(), UsedLlm = true };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Anomaly explanation failed for {Device} {Rule}", evt.DeviceName, evt.Rule);
            return WithFallback(evt);
        }
    }

    /// <summary>发布提醒：触发事件并弹出非模态通知（Growl），不阻塞调用线程。</summary>
    public void Publish(AnomalyEvent evt)
    {
        try
        {
            NotificationRaised?.Invoke(evt);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Anomaly notification handler failed for {Device}", evt.DeviceName);
        }

        if (_dialog is null)
            return;
        var text = AssistantMonitoringVocabulary.FormatNotification(evt);
        UiDispatcher.Dispatch(() =>
        {
            try
            {
                _dialog.NotifyWarning(text);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Anomaly dialog notification failed");
            }
        });
    }

    private LlmEndpoint? ResolveEndpoint()
    {
        var aiModel = _settings?.AiModel;
        if (aiModel is not { IsUsable: true })
            return null;
        return new LlmEndpoint(
            new Uri(aiModel.EndpointUrl.Trim()),
            string.IsNullOrWhiteSpace(aiModel.ApiKey) ? null : aiModel.ApiKey.Trim(),
            string.IsNullOrWhiteSpace(aiModel.ModelName) ? null : aiModel.ModelName.Trim(),
            aiModel.EffectiveContextTokens,
            AiModelConfig.SelectEffort(aiModel.ReasoningEffort, "分析异常事件原因"),
            LlmEndpoint.ResolveProtocol(aiModel));
    }

    /// <summary>立即生成规则兜底解释事件，不等待大模型。</summary>
    public AnomalyEvent WithRuleFallback(AnomalyEvent evt)
        => string.IsNullOrWhiteSpace(evt.Explanation) ? WithFallback(evt) : evt;

    private static AnomalyEvent WithFallback(AnomalyEvent evt)
        => evt with
        {
            Explanation = AssistantMonitoringVocabulary.FallbackExplanation(evt.Rule),
            UsedLlm = false,
        };
}
