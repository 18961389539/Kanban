using System.Text.RegularExpressions;
using Kanban.ComponentModel;

namespace Kanban.Collector.Core.Models;

/// <summary>
/// AI 问答的远程模型配置。启用且地址合法时，问答走远程 OpenAI 兼容服务
/// （如自建推理服务或中转 API）；未配置时问答页提示去设置中配置，不做本地模型兜底。
/// </summary>
public partial class AiModelConfig : ObservableObject
{
    private bool _enabled;

    /// <summary>是否使用远程模型服务。关闭时问答会提示尚未配置。</summary>
    public bool Enabled
    {
        get => _enabled;
        set => SetProperty(ref _enabled, value);
    }

    private string _endpointUrl = "";

    /// <summary>服务基地址（不含 /chat/completions），例如 https://controlworks.cn/v1。</summary>
    public string EndpointUrl
    {
        get => _endpointUrl;
        set => SetProperty(ref _endpointUrl, value);
    }

    private string _apiKey = "";

    /// <summary>API 密钥（Bearer 令牌）。无需鉴权的服务可留空。</summary>
    public string ApiKey
    {
        get => _apiKey;
        set => SetProperty(ref _apiKey, value);
    }

    private string _modelName = "";

    /// <summary>模型名称，例如 Qwen4-35B-A3B。远程 OpenAI 兼容服务通常必填。</summary>
    public string ModelName
    {
        get => _modelName;
        set => SetProperty(ref _modelName, value);
    }

    /// <summary>思考强度档位，默认最大。取值见 <see cref="SupportedEfforts"/>；未识别的值按最大档处理。</summary>
    public static IReadOnlyList<string> SupportedEfforts { get; } = ["none", "low", "medium", "high", "max"];

    public const string DefaultReasoningEffort = "max";

    private string _reasoningEffort = DefaultReasoningEffort;

    /// <summary>
    /// 思考强度：none / low / medium / high / max，作为 reasoning_effort 发给远程模型。
    /// 旧配置没有这个字段时保持默认（最大档），避免升级后思考被静默调低。
    /// </summary>
    public string ReasoningEffort
    {
        get => _reasoningEffort;
        set => SetProperty(ref _reasoningEffort, NormalizeEffort(value));
    }

    /// <summary>发给模型的思考强度：空值或未识别的值回落到最大档。</summary>
    public string EffectiveReasoningEffort => NormalizeEffort(_reasoningEffort);

    public static string NormalizeEffort(string? value)
    {
        var trimmed = value?.Trim().ToLowerInvariant();
        return trimmed != null && SupportedEfforts.Contains(trimmed) ? trimmed : DefaultReasoningEffort;
    }

    /// <summary>OpenAI Chat Completions 协议（/v1/chat/completions）。</summary>
    public const string ProtocolChatCompletions = "chat-completions";

    /// <summary>OpenAI Responses 协议（/v1/responses）。</summary>
    public const string ProtocolResponses = "responses";

    /// <summary>远程服务可选的接口协议。</summary>
    public static IReadOnlyList<string> SupportedProtocols { get; } = [ProtocolChatCompletions, ProtocolResponses];

    public const string DefaultApiProtocol = ProtocolChatCompletions;

    private string _apiProtocol = DefaultApiProtocol;

    /// <summary>
    /// 远程服务使用的接口协议：chat-completions 或 responses。
    /// 旧配置没有这个字段时保持默认（Chat Completions），避免升级后协议被静默改走 Responses。
    /// </summary>
    public string ApiProtocol
    {
        get => _apiProtocol;
        set => SetProperty(ref _apiProtocol, NormalizeProtocol(value));
    }

    /// <summary>发给请求的接口协议：空值或未识别的值回落到 Chat Completions。</summary>
    public string EffectiveApiProtocol => NormalizeProtocol(_apiProtocol);

    public static string NormalizeProtocol(string? value)
    {
        var trimmed = value?.Trim().ToLowerInvariant();
        return trimmed != null && SupportedProtocols.Contains(trimmed) ? trimmed : DefaultApiProtocol;
    }

    /// <summary>未显式配置上下文长度时的保守默认值（token）；不再一律按 256K 估算。</summary>
    public const int DefaultContextTokens = 32 * 1024;

    /// <summary>允许配置的上下文长度上限（token）。</summary>
    public const int MaxContextTokens = 1024 * 1024;

    private static readonly Regex ContextHintPattern = new(
        @"(?<k>\d{2,4})\s*k\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private int _contextTokens;

    /// <summary>
    /// 远程模型的上下文窗口（输入+输出 token）。0 表示按模型名自动推断；
    /// 显式配置值优先，避免把不支持 256K 的模型按 256K 分配输入预算而截断或报错。
    /// </summary>
    public int ContextTokens
    {
        get => _contextTokens;
        set => SetProperty(ref _contextTokens, value < 0 ? 0 : Math.Min(value, MaxContextTokens));
    }

    /// <summary>
    /// 实际用于输入预算的上下文长度：显式配置优先，其次从模型名里的 128K/256K 等标记推断，
    /// 都没有时回落到保守默认值。
    /// </summary>
    public int EffectiveContextTokens
    {
        get
        {
            if (_contextTokens > 0)
                return Math.Min(_contextTokens, MaxContextTokens);
            return InferContextTokens(ModelName);
        }
    }

    public static int InferContextTokens(string? modelName)
    {
        var name = modelName?.Trim() ?? "";
        var match = ContextHintPattern.Match(name);
        if (match.Success && int.TryParse(match.Groups["k"].Value, out var k))
        {
            var tokens = k * 1024;
            if (tokens >= 4096 && tokens <= MaxContextTokens)
                return tokens;
        }

        // 常见长上下文系列仍给出保守值，未明确标注长度的模型一律按默认窗口处理。
        return DefaultContextTokens;
    }

    /// <summary>
    /// 按任务复杂度动态选择思考强度。只有默认最大档（旧配置或未显式调整）才参与动态选择，
    /// 用户手动指定的档位始终被尊重。
    /// </summary>
    public static string SelectEffort(string? configuredEffort, string? question, int distinctToolKinds = 0)
    {
        var configured = NormalizeEffort(configuredEffort);
        if (!string.Equals(configured, DefaultReasoningEffort, StringComparison.Ordinal))
            return configured;
        var text = question ?? "";
        if (ContainsAny(text, "根因", "原因", "诊断", "排查", "方案", "评估", "为什么会", "为什么", "怎么解决", "分析一下",
                "root cause", "why", "diagnos", "investigat", "troubleshoot", "cause", "reason", "how to fix", "analyze", "analysis",
                "causa", "por que", "porque", "diagnóstico", "investigar", "analisar", "análise", "solução",
                "根本原因", "診断", "トラブルシューティング", "調査", "なぜ", "どうして", "対策", "解決方法", "分析")
            || distinctToolKinds >= 4)
            return "high";
        if (ContainsAny(text, "对比", "比较", "环比", "同比", "趋势", "跨月", "全年", "排名", "最低", "最差", "统计", "联网", "标准", "规范", "资料",
                "compare", "comparison", "trend", "versus", "vs ", "rank", "lowest", "worst", "statistic", "standard", "web search", "search online",
                "comparar", "comparação", "tendência", "ranking", "pior", "estatística", "padrão", "pesquisar", "pesquisa",
                "比較", "対比", "前日比", "トレンド", "推移", "傾向", "ランキング", "順位", "最低", "最悪", "統計", "基準", "標準", "検索"))
            return "medium";
        return "low";
    }

    private static bool ContainsAny(string text, params string[] words)
        => words.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>远程端点是否可用：已启用且地址为合法的 http/https 绝对地址。</summary>
    public bool IsUsable
        => Enabled
            && Uri.TryCreate(EndpointUrl.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>创建独立快照，供设置草稿与跨线程克隆使用。</summary>
    public AiModelConfig CreateSnapshot() => new()
    {
        Enabled = Enabled,
        EndpointUrl = EndpointUrl,
        ApiKey = ApiKey,
        ModelName = ModelName,
        ReasoningEffort = EffectiveReasoningEffort,
        ApiProtocol = EffectiveApiProtocol,
        ContextTokens = EffectiveContextTokens,
    };
}