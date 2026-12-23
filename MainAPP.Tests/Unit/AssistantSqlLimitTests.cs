using System.Runtime.CompilerServices;
using Kanban.Collector.Core.Models;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public class AssistantSqlLimitTests
{
    [Fact]
    public void Limits_AreSetForMultiRoundQueries()
    {
        Assert.Equal(50, AssistantConversation.MaxToolRounds);
        Assert.Equal(12, AssistantConversation.MaxSqlCallsPerQuestion);
    }

    [Fact]
    public async Task SqlCalls_AreCapped_AndTheModelIsToldToStop()
    {
        var broker = new CountingBroker();
        var chat = new RepeatedSqlChat();
        var conversation = new AssistantConversation(chat, broker);
        var events = new List<AssistantStreamEvent>();

        await conversation.AskAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/"), "sk-test", "test-model"),
            "最近三个月的生产情况",
            null,
            null,
            step => events.Add(step),
            new List<string>(),
            CancellationToken.None);

        // 真实 SQL 只执行上限次数，之后被拦截
        Assert.Equal(AssistantConversation.MaxSqlCallsPerQuestion, broker.QuerySqlCalls);
        Assert.Equal(0, broker.ExecuteSqlCalls);

        // 被拦截的轮次里，模型收到的是"次数已达上限"的 tool 结果
        Assert.True(chat.ToolResults.Any(text => text.Contains("已达上限", StringComparison.Ordinal)),
            "实际 tool 结果：" + string.Join(" || ", chat.ToolResults));

        // 模型拿到提示后正常收尾，回答落盘
        Assert.Equal("查完了，产量 12000 件。", ExtractAnswer(chat));
    }

    [Fact]
    public async Task NonSqlTools_AreNotCapped()
    {
        var broker = new CountingBroker();
        var chat = new RepeatedToolChat("list_alarms");
        var conversation = new AssistantConversation(chat, broker);

        await conversation.AskAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/"), "sk-test", "test-model"),
            "今天有哪些报警",
            null,
            null,
            _ => { },
            new List<string>(),
            CancellationToken.None);

        // 非 SQL 工具不受 12 次上限影响，可以一直用到按问题复杂度分配的轮次预算
        Assert.Equal(AssistantToolBudget.For("今天有哪些报警"), broker.OtherCalls);
        Assert.True(broker.OtherCalls <= AssistantConversation.MaxToolRounds);
        Assert.Equal(0, broker.QuerySqlCalls);
    }

    private static string ExtractAnswer(RepeatedSqlChat chat)
        => chat.FinalText;

    private sealed class CountingBroker : IAssistantToolBroker
    {
        public int QuerySqlCalls { get; private set; }

        public int ExecuteSqlCalls { get; private set; }

        public int OtherCalls { get; private set; }

        public IReadOnlyList<AssistantToolSpec> Tools => AssistantToolCatalog.All;

        public string Execute(string name, string argumentsJson, DateTime now, string? selectedDeviceName, string userQuestion, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (name)
            {
                case "query_sql":
                    QuerySqlCalls++;
                    return $"sql 结果 {QuerySqlCalls}";
                case "execute_sql":
                    ExecuteSqlCalls++;
                    return "写入完成";
                default:
                    OtherCalls++;
                    return "其他结果";
            }
        }
    }

    /// <summary>前若干轮一直调 query_sql，一旦看到"已达上限"的 tool 结果就收尾。</summary>
    private sealed class RepeatedSqlChat : ILocalLlamaChatClient
    {
        private int _round;

        public List<string> ToolResults { get; } = [];

        public string FinalText { get; private set; } = "";

        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => Task.FromResult(FinalText);

        public async IAsyncEnumerable<string> StreamAsync(
            LlmEndpoint endpoint, string system, string user,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return FinalText;
            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint,
            IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools,
            bool allowTools,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var lastTool = messages.LastOrDefault(m => m.Role == "tool")?.Content;
            if (lastTool != null)
                ToolResults.Add(lastTool);

            if (!allowTools || (lastTool?.Contains("SQL 查询次数已达上限", StringComparison.Ordinal) ?? false))
            {
                FinalText = "查完了，产量 12000 件。";
                yield return new AssistantChatDelta(FinalText, null);
                yield break;
            }

            // 每轮 SQL 参数不同，避免被“相同参数重复调用”检测提前终止，专门验证 SQL 次数上限。
            var sql = "SELECT " + (_round + 1);
            yield return new AssistantChatDelta(null, [new AssistantToolCall($"c{_round++}", "query_sql", $"{{\"database\":\"production_logs\",\"sql\":\"{sql}\"}}")]);
            await Task.CompletedTask;
        }
    }

    /// <summary>一直调同一个非 SQL 工具，用于验证不受 SQL 上限影响。</summary>
    private sealed class RepeatedToolChat : ILocalLlamaChatClient
    {
        private readonly string _tool;
        private int _round;

        public RepeatedToolChat(string tool) => _tool = tool;

        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => Task.FromResult("回答");

        public async IAsyncEnumerable<string> StreamAsync(
            LlmEndpoint endpoint, string system, string user,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return "回答";
            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint,
            IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools,
            bool allowTools,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (!allowTools)
            {
                yield return new AssistantChatDelta("回答", null);
                yield break;
            }

            // 每轮参数不同，避免被“相同参数重复调用”检测提前终止，专门验证非 SQL 工具不受 12 次上限限制。
            yield return new AssistantChatDelta(null, [new AssistantToolCall($"c{_round++}", _tool, $"{{\"period\":\"今天\",\"device\":\"d{_round}\"}}")]);
            await Task.CompletedTask;
        }
    }
}
