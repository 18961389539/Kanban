using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Kanban.Collector.Core.Models;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public class AiAssistantSettingsTests
{
    [Fact]
    public void ReasoningEffort_DefaultsToMax_AndSnapshotKeepsIt()
    {
        var config = new AiModelConfig();
        Assert.Equal("max", config.ReasoningEffort);
        Assert.Equal("max", config.EffectiveReasoningEffort);

        config.ReasoningEffort = "high";
        var snapshot = config.CreateSnapshot();
        Assert.Equal("high", snapshot.ReasoningEffort);

        // 未识别或空值回落到最大档
        config.ReasoningEffort = "bogus";
        Assert.Equal("max", config.ReasoningEffort);
        config.ReasoningEffort = "";
        Assert.Equal("max", config.EffectiveReasoningEffort);
        config.ReasoningEffort = "LOW";
        Assert.Equal("low", config.ReasoningEffort);
    }

    [Fact]
    public async Task StreamRound_SendsReasoningEffort_WhenEndpointHasIt()
    {
        var sse = "data: {\"choices\":[{\"delta\":{\"content\":\"好\"}}]}\n\ndata: [DONE]\n";
        var handler = new RecordingHandler(sse);
        var client = new LocalLlamaChatClient(handler);

        await foreach (var _ in client.StreamRoundAsync(
            new LlmEndpoint(new Uri("https://controlworks.cn/v1"), "sk-test", "qwen4-35b-a3b-public", AssistantPrompt.RemoteContextTokens, "max"),
            [new AssistantChatMessage("user", "今天几件")],
            [],
            true))
        {
        }

        Assert.Contains("\"model\":\"qwen4-35b-a3b-public\"", handler.Body, StringComparison.Ordinal);
        Assert.Contains("\"reasoning_effort\":\"max\"", handler.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StreamRound_OmitsReasoningEffort_ForLocalEndpoint()
    {
        var sse = "data: {\"choices\":[{\"delta\":{\"content\":\"好\"}}]}\n\ndata: [DONE]\n";
        var handler = new RecordingHandler(sse);
        var client = new LocalLlamaChatClient(handler);

        await foreach (var _ in client.StreamRoundAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/")),
            [new AssistantChatMessage("user", "今天几件")],
            [],
            true))
        {
        }

        Assert.DoesNotContain("reasoning_effort", handler.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Complete_SendsReasoningEffort_WhenEndpointHasIt()
    {
        var handler = new RecordingHandler("{\"choices\":[{\"message\":{\"content\":\"好\"}}]}");
        var client = new LocalLlamaChatClient(handler);

        var text = await client.CompleteAsync(
            new LlmEndpoint(new Uri("https://controlworks.cn/v1"), "sk-test", "qwen4-35b-a3b-public", AssistantPrompt.RemoteContextTokens, "max"),
            "系统",
            "今天几件");

        Assert.Equal("好", text);
        Assert.Contains("\"reasoning_effort\":\"max\"", handler.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void ApiProtocol_DefaultsToChatCompletions_AndSnapshotKeepsIt()
    {
        var config = new AiModelConfig();
        Assert.Equal(AiModelConfig.ProtocolChatCompletions, config.ApiProtocol);
        Assert.Equal(AiModelConfig.ProtocolChatCompletions, config.EffectiveApiProtocol);
        Assert.Equal(AssistantApiProtocol.ChatCompletions, LlmEndpoint.ResolveProtocol(config));
        Assert.Equal(AssistantApiProtocol.ChatCompletions, LlmEndpoint.ResolveProtocol(null));

        config.ApiProtocol = "responses";
        Assert.Equal("responses", config.CreateSnapshot().ApiProtocol);
        Assert.Equal(AssistantApiProtocol.Responses, LlmEndpoint.ResolveProtocol(config));

        // 未识别或空值回落到 Chat Completions
        config.ApiProtocol = "bogus";
        Assert.Equal(AiModelConfig.ProtocolChatCompletions, config.ApiProtocol);
        config.ApiProtocol = "";
        Assert.Equal(AiModelConfig.ProtocolChatCompletions, config.EffectiveApiProtocol);
        config.ApiProtocol = "RESPONSES";
        Assert.Equal("responses", config.ApiProtocol);
    }

    [Fact]
    public async Task ResponsesProtocol_SendsResponsesRequestBody_AndStreamsText()
    {
        var sse =
            "data: {\"type\":\"response.output_text.delta\",\"delta\":\"好\"}\n\n" +
            "data: {\"type\":\"response.completed\",\"response\":{\"output\":[]}}\n\n";
        var handler = new RecordingHandler(sse);
        var client = new LocalLlamaChatClient(handler);
        var endpoint = new LlmEndpoint(
            new Uri("https://controlworks.cn/v1"),
            "sk-test",
            "qwen4-35b-a3b-public",
            AssistantPrompt.RemoteContextTokens,
            "max",
            AssistantApiProtocol.Responses);

        var text = new StringBuilder();
        await foreach (var delta in client.StreamRoundAsync(
            endpoint,
            [new AssistantChatMessage("system", "系统"), new AssistantChatMessage("user", "今天几件")],
            [],
            true))
        {
            if (delta.Text is not null)
                text.Append(delta.Text);
        }

        Assert.Equal("好", text.ToString());
        Assert.Equal("/v1/responses", handler.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer sk-test", handler.Authorization);
        // System.Text.Json 默认把非 ASCII 转义成 \uXXXX，所以期望值也用同一编码生成。
        Assert.Contains($"\"input\":[{{\"role\":\"user\",\"content\":{JsonSerializer.Serialize("今天几件")}}}]", handler.Body, StringComparison.Ordinal);
        Assert.Contains($"\"instructions\":{JsonSerializer.Serialize("系统")}", handler.Body, StringComparison.Ordinal);
        Assert.Contains("\"model\":\"qwen4-35b-a3b-public\"", handler.Body, StringComparison.Ordinal);
        Assert.Contains("\"reasoning\":{\"effort\":\"max\"}", handler.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"messages\":", handler.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResponsesProtocol_ParsesFunctionCall_AndFlattensToolSchema()
    {
        var sse =
            "data: {\"type\":\"response.output_item.added\",\"output_index\":0,\"item\":{\"type\":\"function_call\",\"id\":\"fc_1\",\"call_id\":\"call_abc\",\"name\":\"query_output\",\"arguments\":\"\"}}\n\n" +
            "data: {\"type\":\"response.function_call_arguments.delta\",\"output_index\":0,\"item_id\":\"fc_1\",\"delta\":\"{\\\"period\\\":\\\"今天\\\"}\"}\n\n" +
            "data: {\"type\":\"response.output_item.done\",\"output_index\":0,\"item\":{\"type\":\"function_call\",\"id\":\"fc_1\",\"call_id\":\"call_abc\",\"name\":\"query_output\",\"arguments\":\"{\\\"period\\\":\\\"今天\\\"}\"}}\n\n" +
            "data: {\"type\":\"response.completed\",\"response\":{\"output\":[{\"type\":\"function_call\",\"id\":\"fc_1\",\"call_id\":\"call_abc\",\"name\":\"query_output\",\"arguments\":\"{\\\"period\\\":\\\"今天\\\"}\"}]}}\n\n";
        var handler = new RecordingHandler(sse);
        var client = new LocalLlamaChatClient(handler);
        var endpoint = new LlmEndpoint(
            new Uri("https://controlworks.cn/v1"),
            "sk-test",
            "qwen4-35b-a3b-public",
            AssistantPrompt.RemoteContextTokens,
            "max",
            AssistantApiProtocol.Responses);
        var tool = new AssistantToolSpec(
            "query_output",
            "产量",
            "查询产量。",
            [new AssistantToolParam("period", "时间", false)],
            null);

        IReadOnlyList<AssistantToolCall>? calls = null;
        await foreach (var delta in client.StreamRoundAsync(
            endpoint,
            [new AssistantChatMessage("user", "今天产量")],
            [tool],
            true))
        {
            if (delta.ToolCalls is { Count: > 0 })
                calls = delta.ToolCalls;
        }

        Assert.NotNull(calls);
        var call = Assert.Single(calls);
        Assert.Equal("call_abc", call.Id);
        Assert.Equal("query_output", call.Name);
        Assert.Equal("{\"period\":\"今天\"}", call.ArgumentsJson);
        // Responses 工具是扁平结构：type/name/parameters 平铺，不再嵌套 function。
        Assert.Contains("\"tools\":[{\"type\":\"function\",\"name\":\"query_output\"", handler.Body, StringComparison.Ordinal);
        Assert.Contains("\"tool_choice\":\"auto\"", handler.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResponsesProtocol_Complete_ParsesOutputText()
    {
        var handler = new RecordingHandler(
            "{\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"好\"}]}]}");
        var client = new LocalLlamaChatClient(handler);
        var endpoint = new LlmEndpoint(
            new Uri("https://controlworks.cn/v1"),
            "sk-test",
            "qwen4-35b-a3b-public",
            AssistantPrompt.RemoteContextTokens,
            "max",
            AssistantApiProtocol.Responses);

        var text = await client.CompleteAsync(endpoint, "系统", "今天几件");

        Assert.Equal("好", text);
        Assert.Equal("/v1/responses", handler.RequestUri!.AbsolutePath);
        Assert.Contains($"\"instructions\":{JsonSerializer.Serialize("系统")}", handler.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"stream\":true", handler.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompleteAsync_RetriesOnTransient429And503_AndSucceeds()
    {
        var handler = new SequenceHandler(
            () => new HttpResponseMessage(HttpStatusCode.TooManyRequests),
            () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            () => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"重试成功\"}}]}", Encoding.UTF8, "application/json"),
            });
        var client = new LocalLlamaChatClient(handler, TimeSpan.FromMilliseconds(1));
        var endpoint = new LlmEndpoint(new Uri("https://example.com/"), "sk-test", "model");

        var reply = await client.CompleteAsync(endpoint, "sys", "hi");

        Assert.Equal("重试成功", reply);
        Assert.Equal(3, handler.Attempts);
    }

    [Fact]
    public async Task CompleteAsync_DoesNotRetryOn400BadRequest()
    {
        var handler = new SequenceHandler(() => new HttpResponseMessage(HttpStatusCode.BadRequest));
        var client = new LocalLlamaChatClient(handler, TimeSpan.FromMilliseconds(1));
        var endpoint = new LlmEndpoint(new Uri("https://example.com/"), "sk-test", "model");

        await Assert.ThrowsAsync<AssistantUserException>(() => client.CompleteAsync(endpoint, "sys", "hi"));
        Assert.Equal(1, handler.Attempts);
    }

    private sealed class SequenceHandler : HttpMessageHandler
    {
        private readonly Func<HttpResponseMessage>[] _responses;

        public SequenceHandler(params Func<HttpResponseMessage>[] responses) => _responses = responses;

        public int Attempts { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var index = Math.Min(Attempts, _responses.Length - 1);
            Attempts++;
            return Task.FromResult(_responses[index]());
        }
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly string _response;

        public RecordingHandler(string response) => _response = response;

        public string Body { get; private set; } = "";

        public Uri? RequestUri { get; private set; }

        public string? Authorization { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            Authorization = request.Headers.Authorization?.ToString();
            Body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_response, Encoding.UTF8, "application/json"),
            };
        }
    }
}
