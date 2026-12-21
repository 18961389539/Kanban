using System.Net;
using System.Net.Http;
using System.Text;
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

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly string _response;

        public RecordingHandler(string response) => _response = response;

        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_response, Encoding.UTF8, "application/json"),
            };
        }
    }
}
