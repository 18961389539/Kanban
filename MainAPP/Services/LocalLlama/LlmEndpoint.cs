using Kanban.Collector.Core.Models;

namespace MainAPP.Services;

/// <summary>远程模型服务使用的接口协议。</summary>
public enum AssistantApiProtocol
{
    /// <summary>OpenAI Chat Completions（/v1/chat/completions）。</summary>
    ChatCompletions,

    /// <summary>OpenAI Responses（/v1/responses）。</summary>
    Responses,
}

/// <summary>
/// 一次问答使用的模型端点：基地址 + 可选鉴权密钥与模型名。
/// 远程 OpenAI 兼容服务需携带 BaseUrl、ApiKey 与 ModelName。
/// </summary>
/// <param name="BaseUrl">服务基地址（不含 /chat/completions 或 /responses），如 http://127.0.0.1:1234/。</param>
/// <param name="ApiKey">Bearer 令牌；无需鉴权时为 null。</param>
/// <param name="ModelName">模型名；未指定时为 null。</param>
/// <param name="ContextTokens">上下文窗口（输入+输出 token）；按 AiModelConfig.EffectiveContextTokens 配置。</param>
/// <param name="ReasoningEffort">思考强度（none/low/medium/high/max），随请求发送；null 表示不发送该参数。</param>
/// <param name="Protocol">接口协议；默认 Chat Completions，Responses 走 /v1/responses。</param>
public readonly record struct LlmEndpoint(
    Uri BaseUrl,
    string? ApiKey = null,
    string? ModelName = null,
    int ContextTokens = AssistantPrompt.LocalContextTokens,
    string? ReasoningEffort = null,
    AssistantApiProtocol Protocol = AssistantApiProtocol.ChatCompletions)
{
    /// <summary>按模型配置解析接口协议：未配置或未识别时回落到 Chat Completions。</summary>
    public static AssistantApiProtocol ResolveProtocol(AiModelConfig? config)
        => string.Equals(config?.EffectiveApiProtocol, AiModelConfig.ProtocolResponses, StringComparison.Ordinal)
            ? AssistantApiProtocol.Responses
            : AssistantApiProtocol.ChatCompletions;
}
