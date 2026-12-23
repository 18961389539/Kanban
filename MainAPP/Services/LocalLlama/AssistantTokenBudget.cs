using Kanban.Collector.Core.Models;

namespace MainAPP.Services;

/// <summary>
/// 按模型实际上下文能力计算输入/输出 token 预算（P1-07）。
/// 显式配置的上下文长度优先；未配置时使用模型名推断或保守默认值，不再一律按 256K 分配。
/// </summary>
public readonly record struct AssistantTokenBudget(int ContextTokens, int ReservedReplyTokens)
{
    public int MaxInputTokens => Math.Max(1, ContextTokens - ReservedReplyTokens);

    public int MaxOutputTokens => ReservedReplyTokens;

    public static AssistantTokenBudget ForModel(
        int contextTokens,
        int reservedReplyTokens = AssistantPrompt.ReservedReplyTokens)
    {
        var context = contextTokens > 0
            ? Math.Min(contextTokens, AiModelConfig.MaxContextTokens)
            : AiModelConfig.DefaultContextTokens;
        var reply = Math.Min(Math.Max(reservedReplyTokens, 256), Math.Max(256, context / 4));
        reply = Math.Min(reply, Math.Max(1, context - 1));
        return new AssistantTokenBudget(context, reply);
    }

    public static AssistantTokenBudget ForConfig(AiModelConfig? config)
        => ForModel(config?.EffectiveContextTokens ?? AiModelConfig.DefaultContextTokens);

    public static AssistantTokenBudget ForEndpoint(LlmEndpoint endpoint)
        => ForModel(endpoint.ContextTokens > 0 ? endpoint.ContextTokens : AssistantPrompt.LocalContextTokens);
}

/// <summary>一次问答估算或回传的 token 用量。</summary>
public readonly record struct AssistantTokenUsage(int PromptTokens, int CompletionTokens)
{
    public int TotalTokens => PromptTokens + CompletionTokens;
}
