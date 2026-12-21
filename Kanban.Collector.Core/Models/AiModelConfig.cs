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

    /// <summary>模型名称，例如 Qwen4-35B-A3B。远程服务通常必填；本地 llama-server 不需要。</summary>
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
    };
}