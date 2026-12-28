using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MainAPP.Resources;

namespace MainAPP.Services;

public interface ILocalLlamaChatClient
{
    Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default);

    IAsyncEnumerable<string> StreamAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default);

    IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
        LlmEndpoint endpoint,
        IReadOnlyList<AssistantChatMessage> messages,
        IReadOnlyList<AssistantToolSpec> tools,
        bool allowTools,
        CancellationToken cancellationToken = default);
}

/// <summary>OpenAI 兼容接口客户端。这一页由用户等待回答，所以时限按一次生成来定，不套卡片洞察的两三秒。</summary>
public sealed class LocalLlamaChatClient : ILocalLlamaChatClient
{
    private const int MaxTransientRetries = 2;

    private static readonly HttpClient SharedClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    })
    {
        Timeout = TimeSpan.FromSeconds(180),
    };

    private readonly HttpClient _client;
    private readonly TimeSpan _retryBaseDelay;

    public LocalLlamaChatClient(HttpMessageHandler? handler = null, TimeSpan? retryBaseDelay = null)
    {
        _client = handler == null
            ? SharedClient
            : new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(180) };
        _retryBaseDelay = retryBaseDelay ?? TimeSpan.FromMilliseconds(300);
    }

    public async Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
    {
        if (endpoint.Protocol == AssistantApiProtocol.Responses)
            return await CompleteResponsesAsync(endpoint, system, user, cancellationToken).ConfigureAwait(false);

        var requestBody = CreateRequest(system, user, endpoint.ModelName, stream: false, endpoint.ReasoningEffort);
        using var response = await SendWithRetryAsync(
            () => CreateRequestMessage(endpoint, requestBody),
            HttpCompletionOption.ResponseContentRead,
            cancellationToken).ConfigureAwait(false);

        var body = await response.Content.ReadFromJsonAsync<ChatResponse>(cancellationToken).ConfigureAwait(false);
        var text = body?.Choices?.FirstOrDefault()?.Message?.Content?.Trim();
        if (string.IsNullOrEmpty(text))
            throw new AssistantUserException(Strings.Assistant_Error_NoReply);
        return text;
    }

    public async IAsyncEnumerable<string> StreamAsync(
        LlmEndpoint endpoint,
        string system,
        string user,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (endpoint.Protocol == AssistantApiProtocol.Responses)
        {
            await foreach (var chunk in StreamResponsesAsync(endpoint, system, user, cancellationToken).ConfigureAwait(false))
                yield return chunk;
            yield break;
        }

        var requestBody = CreateRequest(system, user, endpoint.ModelName, stream: true, endpoint.ReasoningEffort);
        using var response = await SendWithRetryAsync(
            () => CreateRequestMessage(endpoint, requestBody),
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line == null)
                break;
            if (!line.StartsWith("data:", StringComparison.Ordinal))
                continue;
            var payload = line["data:".Length..].Trim();
            if (payload == "[DONE]")
                break;
            var chunk = ReadDelta(payload);
            if (!string.IsNullOrEmpty(chunk))
                yield return chunk;
        }
    }

    public async IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
        LlmEndpoint endpoint,
        IReadOnlyList<AssistantChatMessage> messages,
        IReadOnlyList<AssistantToolSpec> tools,
        bool allowTools,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (endpoint.Protocol == AssistantApiProtocol.Responses)
        {
            await foreach (var delta in StreamRoundResponsesAsync(endpoint, messages, tools, allowTools, cancellationToken).ConfigureAwait(false))
                yield return delta;
            yield break;
        }

        var roundBody = CreateRoundRequest(messages, tools, allowTools, endpoint.ModelName, endpoint.ReasoningEffort);
        using var response = await SendWithRetryAsync(() =>
        {
            var httpRequest = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint.BaseUrl, "v1/chat/completions"))
            {
                Content = new StringContent(roundBody, Encoding.UTF8, "application/json"),
            };
            ApplyAuth(httpRequest, endpoint);
            return httpRequest;
        }, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

        var held = new StringBuilder();
        var raw = new StringBuilder();
        var released = false;
        var calls = new Dictionary<int, MutableToolCall>();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line == null)
                break;
            if (!line.StartsWith("data:", StringComparison.Ordinal))
                continue;
            var payload = line["data:".Length..].Trim();
            if (payload == "[DONE]")
                break;
            if (!TryReadRound(payload, out var content, calls))
                continue;
            if (string.IsNullOrEmpty(content))
                continue;
            raw.Append(content);
            if (released)
            {
                yield return new AssistantChatDelta(content, null);
                continue;
            }

            held.Append(content);
            if (held.ToString().TrimStart().StartsWith('<'))
                continue;
            released = true;
            yield return new AssistantChatDelta(held.ToString(), null);
        }

        IReadOnlyList<AssistantToolCall> chosen = FinishCalls(calls);
        if (chosen.Count == 0)
            chosen = AssistantToolXml.ReadCalls(raw.ToString());
        if (chosen.Count > 0)
            yield return new AssistantChatDelta(null, chosen);
        else if (!released && held.Length > 0)
        {
            var text = held.ToString().Trim();
            if (text.Length > 0)
                yield return new AssistantChatDelta(text, null);
        }
    }

    // ── OpenAI Responses 协议（/v1/responses）──

    private async Task<string> CompleteResponsesAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken)
    {
        var body = CreateResponsesRequest(
            [new AssistantChatMessage("user", user)],
            [],
            allowTools: false,
            stream: false,
            endpoint.ModelName,
            endpoint.ReasoningEffort,
            system);
        using var response = await SendWithRetryAsync(
            () => CreateResponsesRequestMessage(endpoint, body),
            HttpCompletionOption.ResponseContentRead,
            cancellationToken).ConfigureAwait(false);

        var raw = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var text = ParseResponsesResponse(raw).Trim();
        if (string.IsNullOrEmpty(text))
            throw new AssistantUserException(Strings.Assistant_Error_NoReply);
        return text;
    }

    private async IAsyncEnumerable<string> StreamResponsesAsync(
        LlmEndpoint endpoint,
        string system,
        string user,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var body = CreateResponsesRequest(
            [new AssistantChatMessage("user", user)],
            [],
            allowTools: false,
            stream: true,
            endpoint.ModelName,
            endpoint.ReasoningEffort,
            system);
        using var response = await SendWithRetryAsync(
            () => CreateResponsesRequestMessage(endpoint, body),
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        var ignored = new Dictionary<int, MutableToolCall>();
        var emitted = false;
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line == null)
                break;
            if (!line.StartsWith("data:", StringComparison.Ordinal))
                continue;
            var payload = line["data:".Length..].Trim();
            if (payload == "[DONE]")
                break;
            if (payload.Length == 0)
                continue;
            var (delta, done, fallback) = ReadResponsesEvent(payload, ignored);
            if (!string.IsNullOrEmpty(delta))
            {
                emitted = true;
                yield return delta;
            }

            if (!done)
                continue;
            if (!emitted && !string.IsNullOrEmpty(fallback))
                yield return fallback;
            break;
        }
    }

    private async IAsyncEnumerable<AssistantChatDelta> StreamRoundResponsesAsync(
        LlmEndpoint endpoint,
        IReadOnlyList<AssistantChatMessage> messages,
        IReadOnlyList<AssistantToolSpec> tools,
        bool allowTools,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var body = CreateResponsesRequest(
            messages,
            tools,
            allowTools,
            stream: true,
            endpoint.ModelName,
            endpoint.ReasoningEffort);
        using var response = await SendWithRetryAsync(
            () => CreateResponsesRequestMessage(endpoint, body),
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        var calls = new Dictionary<int, MutableToolCall>();
        var emitted = false;
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line == null)
                break;
            if (!line.StartsWith("data:", StringComparison.Ordinal))
                continue;
            var payload = line["data:".Length..].Trim();
            if (payload == "[DONE]")
                break;
            if (payload.Length == 0)
                continue;
            var (delta, done, fallback) = ReadResponsesEvent(payload, calls);
            if (!string.IsNullOrEmpty(delta))
            {
                emitted = true;
                yield return new AssistantChatDelta(delta, null);
            }

            if (!done)
                continue;
            if (!emitted && !string.IsNullOrEmpty(fallback))
                yield return new AssistantChatDelta(fallback, null);
            break;
        }

        var chosen = FinishCalls(calls);
        if (chosen.Count > 0)
            yield return new AssistantChatDelta(null, chosen);
    }

    private static string CreateResponsesRequest(
        IReadOnlyList<AssistantChatMessage> messages,
        IReadOnlyList<AssistantToolSpec> tools,
        bool allowTools,
        bool stream,
        string? modelName,
        string? reasoningEffort,
        string? instructions = null)
    {
        var payload = new JsonObject
        {
            ["stream"] = stream,
            ["input"] = ResponsesInput(messages),
        };
        var systemText = instructions;
        if (string.IsNullOrWhiteSpace(systemText))
        {
            var systems = messages
                .Where(message => message.Role == "system" && !string.IsNullOrWhiteSpace(message.Content))
                .Select(message => message.Content!.Trim())
                .ToList();
            if (systems.Count > 0)
                systemText = string.Join("\n\n", systems);
        }

        if (!string.IsNullOrWhiteSpace(systemText))
            payload["instructions"] = systemText;
        if (!string.IsNullOrWhiteSpace(modelName))
            payload["model"] = modelName.Trim();
        if (!string.IsNullOrWhiteSpace(reasoningEffort))
            payload["reasoning"] = new JsonObject { ["effort"] = reasoningEffort.Trim() };
        if (tools.Count > 0)
        {
            payload["tools"] = ResponsesToolJson(tools);
            payload["tool_choice"] = allowTools ? "auto" : "none";
        }

        return payload.ToJsonString();
    }

    private static JsonArray ResponsesInput(IReadOnlyList<AssistantChatMessage> messages)
    {
        var array = new JsonArray();
        foreach (var message in messages)
        {
            if (message.Role == "system")
                continue;
            if (!string.IsNullOrEmpty(message.ToolCallId))
            {
                array.Add(new JsonObject
                {
                    ["type"] = "function_call_output",
                    ["call_id"] = message.ToolCallId,
                    ["output"] = message.Content ?? "",
                });
                continue;
            }

            if (!string.IsNullOrEmpty(message.Content))
            {
                array.Add(new JsonObject
                {
                    ["role"] = message.Role,
                    ["content"] = message.Content,
                });
            }

            if (message.ToolCalls is not { Count: > 0 })
                continue;
            foreach (var call in message.ToolCalls)
            {
                array.Add(new JsonObject
                {
                    ["type"] = "function_call",
                    ["call_id"] = call.Id,
                    ["name"] = call.Name,
                    ["arguments"] = call.ArgumentsJson,
                });
            }
        }

        return array;
    }

    private static JsonArray ResponsesToolJson(IReadOnlyList<AssistantToolSpec> tools)
    {
        var array = new JsonArray();
        foreach (var tool in tools)
        {
            var properties = new JsonObject();
            var required = new JsonArray();
            foreach (var param in tool.Parameters)
            {
                properties[param.Name] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = param.Description,
                };
                if (param.Required)
                    required.Add(param.Name);
            }

            array.Add(new JsonObject
            {
                ["type"] = "function",
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["parameters"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = properties,
                    ["required"] = required,
                },
            });
        }

        return array;
    }

    private static HttpRequestMessage CreateResponsesRequestMessage(LlmEndpoint endpoint, string body)
    {
        var httpRequest = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint.BaseUrl, "v1/responses"))
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        ApplyAuth(httpRequest, endpoint);
        return httpRequest;
    }

    private static string ParseResponsesResponse(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return ExtractResponsesText(document.RootElement);
        }
        catch (JsonException)
        {
            return "";
        }
    }

    /// <summary>解析 Responses 流式事件：输出文本增量、工具调用（函数调用参数）以及完成信号。</summary>
    private static (string? Delta, bool Done, string? Fallback) ReadResponsesEvent(string payload, Dictionary<int, MutableToolCall> calls)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            var type = ReadString(root, "type");
            switch (type)
            {
                case "response.output_text.delta":
                    return (ReadString(root, "delta"), false, null);
                case "response.function_call_arguments.delta":
                {
                    var call = GetOrCreateCall(calls, ReadInt(root, "output_index"));
                    if (ReadString(root, "delta") is { Length: > 0 } piece)
                        call.Arguments.Append(piece);
                    return (null, false, null);
                }
                case "response.output_item.added":
                case "response.output_item.done":
                {
                    if (root.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.Object)
                    {
                        var index = ReadInt(root, "output_index");
                        if (item.TryGetProperty("index", out var itemIndex) && itemIndex.TryGetInt32(out var parsed))
                            index = parsed;
                        CaptureFunctionCall(calls, item, index, final: type == "response.output_item.done");
                    }

                    return (null, false, null);
                }
                case "response.completed":
                {
                    string? fallback = null;
                    if (root.TryGetProperty("response", out var completed) && completed.ValueKind == JsonValueKind.Object)
                    {
                        CaptureCompletedCalls(calls, completed);
                        fallback = ExtractResponsesText(completed);
                    }

                    return (null, true, fallback);
                }
                case "response.failed":
                case "response.incomplete":
                case "error":
                    return (null, true, null);
                default:
                    return (null, false, null);
            }
        }
        catch (JsonException)
        {
            return (null, false, null);
        }
    }

    private static void CaptureCompletedCalls(Dictionary<int, MutableToolCall> calls, JsonElement response)
    {
        if (!response.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
            return;
        var index = 0;
        foreach (var item in output.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object)
                CaptureFunctionCall(calls, item, index, final: true);
            index++;
        }
    }

    private static void CaptureFunctionCall(Dictionary<int, MutableToolCall> calls, JsonElement item, int index, bool final)
    {
        if (!string.Equals(ReadString(item, "type"), "function_call", StringComparison.Ordinal))
            return;
        var call = GetOrCreateCall(calls, index);
        if (ReadString(item, "call_id") is { Length: > 0 } id)
            call.Id = id;
        if (ReadString(item, "name") is { Length: > 0 } name)
            call.Name = name;
        var arguments = ReadString(item, "arguments");
        if (arguments is null)
            return;
        if (final)
        {
            call.Arguments.Clear();
            call.Arguments.Append(arguments);
        }
        else if (call.Arguments.Length == 0)
        {
            call.Arguments.Append(arguments);
        }
    }

    private static MutableToolCall GetOrCreateCall(Dictionary<int, MutableToolCall> calls, int index)
    {
        if (!calls.TryGetValue(index, out var call))
            calls[index] = call = new MutableToolCall();
        return call;
    }

    private static string ExtractResponsesText(JsonElement root)
    {
        var builder = new StringBuilder();
        if (root.TryGetProperty("output_text", out var flat) && flat.ValueKind == JsonValueKind.String)
            builder.Append(flat.GetString());
        if (!root.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
            return builder.ToString();
        foreach (var item in output.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !string.Equals(ReadString(item, "type"), "message", StringComparison.Ordinal)
                || !item.TryGetProperty("content", out var content)
                || content.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var part in content.EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.Object
                    && string.Equals(ReadString(part, "type"), "output_text", StringComparison.Ordinal)
                    && ReadString(part, "text") is { Length: > 0 } text)
                    builder.Append(text);
            }
        }

        return builder.ToString();
    }

    private static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int ReadInt(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var parsed)
            ? parsed
            : -1;

    private async Task<HttpResponseMessage> SendWithRetryAsync(
        Func<HttpRequestMessage> requestFactory,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage? response = null;
            try
            {
                using var httpRequest = requestFactory();
                response = await _client
                    .SendAsync(httpRequest, completionOption, cancellationToken)
                    .ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                    return response;

                var status = (int)response.StatusCode;
                if (attempt < MaxTransientRetries && IsTransientStatus(status))
                {
                    var delay = RetryDelay(attempt, response);
                    response.Dispose();
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                response.Dispose();
                throw new AssistantUserException(string.Format(Strings.Assistant_Error_HttpStatus, status));
            }
            catch (HttpRequestException) when (attempt < MaxTransientRetries && !cancellationToken.IsCancellationRequested)
            {
                response?.Dispose();
                await Task.Delay(RetryDelay(attempt, null), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static bool IsTransientStatus(int statusCode)
        => statusCode is 408 or 429 or 502 or 503 or 504;

    private TimeSpan RetryDelay(int attempt, HttpResponseMessage? response)
    {
        if (response?.Headers.RetryAfter?.Delta is { } delta && delta > TimeSpan.Zero && delta <= TimeSpan.FromSeconds(5))
            return delta;
        return TimeSpan.FromMilliseconds(_retryBaseDelay.TotalMilliseconds * (1 << attempt));
    }

    private static string CreateRoundRequest(
        IReadOnlyList<AssistantChatMessage> messages,
        IReadOnlyList<AssistantToolSpec> tools,
        bool allowTools,
        string? modelName = null,
        string? reasoningEffort = null)
    {
        var payload = new JsonObject
        {
            ["stream"] = true,
            ["messages"] = new JsonArray(messages.Select(MessageJson).ToArray()),
        };
        if (!string.IsNullOrWhiteSpace(modelName))
            payload["model"] = modelName.Trim();
        if (!string.IsNullOrWhiteSpace(reasoningEffort))
            payload["reasoning_effort"] = reasoningEffort.Trim();
        if (tools.Count > 0)
        {
            payload["tools"] = ToolJson(tools);
            payload["tool_choice"] = allowTools ? "auto" : "none";
        }

        return payload.ToJsonString();
    }

    private static JsonObject MessageJson(AssistantChatMessage message)
    {
        var node = new JsonObject
        {
            ["role"] = message.Role,
            ["content"] = message.Content ?? "",
        };
        if (message.ToolCalls is { Count: > 0 })
        {
            var calls = new JsonArray();
            foreach (var call in message.ToolCalls)
            {
                calls.Add(new JsonObject
                {
                    ["id"] = call.Id,
                    ["type"] = "function",
                    ["function"] = new JsonObject
                    {
                        ["name"] = call.Name,
                        ["arguments"] = call.ArgumentsJson,
                    },
                });
            }

            node["tool_calls"] = calls;
        }

        if (!string.IsNullOrEmpty(message.ToolCallId))
            node["tool_call_id"] = message.ToolCallId;
        if (!string.IsNullOrEmpty(message.Name))
            node["name"] = message.Name;
        return node;
    }

    private static JsonArray ToolJson(IReadOnlyList<AssistantToolSpec> tools)
    {
        var array = new JsonArray();
        foreach (var tool in tools)
        {
            var properties = new JsonObject();
            var required = new JsonArray();
            foreach (var param in tool.Parameters)
            {
                properties[param.Name] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = param.Description,
                };
                if (param.Required)
                    required.Add(param.Name);
            }

            array.Add(new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["parameters"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = properties,
                        ["required"] = required,
                    },
                },
            });
        }

        return array;
    }

    private static bool TryReadRound(string payload, out string? content, Dictionary<int, MutableToolCall> calls)
    {
        content = null;
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (!document.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
                return false;
            if (!choices[0].TryGetProperty("delta", out var delta))
                return false;
            if (delta.TryGetProperty("content", out var text) && text.ValueKind == JsonValueKind.String)
                content = text.GetString();
            if (!delta.TryGetProperty("tool_calls", out var toolCalls))
                return true;
            foreach (var item in toolCalls.EnumerateArray())
            {
                var index = item.TryGetProperty("index", out var indexValue) && indexValue.TryGetInt32(out var parsed)
                    ? parsed
                    : calls.Count;
                if (!calls.TryGetValue(index, out var call))
                    calls[index] = call = new MutableToolCall();
                if (item.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } found)
                    call.Id = found;
                if (!item.TryGetProperty("function", out var function))
                    continue;
                if (function.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } toolName)
                    call.Name += toolName;
                if (function.TryGetProperty("arguments", out var arguments) && arguments.GetString() is string piece)
                    call.Arguments.Append(piece);
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static List<AssistantToolCall> FinishCalls(Dictionary<int, MutableToolCall> calls)
        => calls
            .OrderBy(pair => pair.Key)
            .Select(pair => pair.Value)
            .Where(call => call.Name.Length > 0)
            .Select((call, index) => new AssistantToolCall(
                call.Id.Length == 0 ? "call_" + index : call.Id,
                call.Name,
                call.Arguments.Length == 0 ? "{}" : call.Arguments.ToString()))
            .ToList();

    private sealed class MutableToolCall
    {
        public string Id { get; set; } = "";

        public string Name { get; set; } = "";

        public StringBuilder Arguments { get; } = new();
    }

    private static ChatRequest CreateRequest(string system, string user, string? modelName, bool stream, string? reasoningEffort = null) => new(
    [
        new ChatMessage("system", system),
        new ChatMessage("user", user),
    ])
    {
        Stream = stream,
        Model = string.IsNullOrWhiteSpace(modelName) ? null : modelName.Trim(),
        ReasoningEffort = string.IsNullOrWhiteSpace(reasoningEffort) ? null : reasoningEffort.Trim(),
    };

    /// <summary>组装带鉴权的请求：远程服务需要 Bearer 密钥；本地 llama-server 无密钥。</summary>
    private static HttpRequestMessage CreateRequestMessage(LlmEndpoint endpoint, ChatRequest request)
    {
        var httpRequest = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint.BaseUrl, "v1/chat/completions"))
        {
            Content = JsonContent.Create(request),
        };
        ApplyAuth(httpRequest, endpoint);
        return httpRequest;
    }

    private static void ApplyAuth(HttpRequestMessage request, LlmEndpoint endpoint)
    {
        if (!string.IsNullOrWhiteSpace(endpoint.ApiKey))
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", endpoint.ApiKey.Trim());
    }

    private static string? ReadDelta(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (!document.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
                return null;
            if (!choices[0].TryGetProperty("delta", out var delta))
                return null;
            return delta.TryGetProperty("content", out var content) ? content.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record ChatRequest(
        [property: JsonPropertyName("messages")] IReadOnlyList<ChatMessage> Messages)
    {
        [JsonPropertyName("stream")]
        public bool Stream { get; init; }

        /// <summary>远程服务必填的模型名；未指定时为 null（不序列化该字段）。</summary>
        [JsonPropertyName("model")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Model { get; init; }

        /// <summary>思考强度（none/low/medium/high/max）；为 null 时不发送。</summary>
        [JsonPropertyName("reasoning_effort")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ReasoningEffort { get; init; }
    }

    private sealed record ChatMessage(
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("content")] string Content);

    private sealed class ChatResponse
    {
        [JsonPropertyName("choices")]
        public List<ChatChoice>? Choices { get; set; }
    }

    private sealed class ChatChoice
    {
        [JsonPropertyName("message")]
        public ChatReply? Message { get; set; }
    }

    private sealed class ChatReply
    {
        [JsonPropertyName("content")]
        public string? Content { get; set; }
    }
}
