namespace MainAPP.Services;

/// <summary>
/// 一次问答使用的模型端点：基地址 + 可选鉴权密钥与模型名。
/// 本地 llama-server 只有 BaseUrl；远程 OpenAI 兼容服务还需携带 ApiKey 与 ModelName。
/// </summary>
/// <param name="BaseUrl">服务基地址（不含 /chat/completions），如 http://127.0.0.1:1234/。</param>
/// <param name="ApiKey">Bearer 令牌；无需鉴权时为 null。</param>
/// <param name="ModelName">模型名；本地单模型服务为 null。</param>
/// <param name="ContextTokens">上下文窗口（输入+输出 token）。本地 llama-server 与其 -c 一致为 16K；远程模型按 AiModelConfig.EffectiveContextTokens 配置。</param>
/// <param name="ReasoningEffort">思考强度（none/low/medium/high/max），随请求作为 reasoning_effort 发送；null 表示不发送该参数。</param>
public readonly record struct LlmEndpoint(
    Uri BaseUrl,
    string? ApiKey = null,
    string? ModelName = null,
    int ContextTokens = AssistantPrompt.LocalContextTokens,
    string? ReasoningEffort = null);