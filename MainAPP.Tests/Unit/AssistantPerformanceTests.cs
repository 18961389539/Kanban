using System.Diagnostics;
using System.Runtime.CompilerServices;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;
using MainAPP.Services;
using MainAPP.ViewModels;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class AssistantPerformanceTests
{
    // ──────────── 意图识别与复杂度分层 ────────────

    [Theory]
    [InlineData("今天产量多少", AssistantIntentKind.ProductionQuery, AssistantComplexityLevel.Simple, 1, "none", true)]
    [InlineData("当前设备状态", AssistantIntentKind.DeviceStatus, AssistantComplexityLevel.Simple, 1, "none", true)]
    [InlineData("今天OEE怎么样", AssistantIntentKind.OeeQuery, AssistantComplexityLevel.Light, 2, "low", false)]
    [InlineData("昨天和今天产量对比", AssistantIntentKind.Comparison, AssistantComplexityLevel.Low, 4, "low", false)]
    [InlineData("为什么今天产量下降", AssistantIntentKind.RootCause, AssistantComplexityLevel.Medium, 8, "medium", false)]
    [InlineData("分析过去30天故障", AssistantIntentKind.FaultAnalysis, AssistantComplexityLevel.High, 15, "high", false)]
    [InlineData("综合设备改善报告", AssistantIntentKind.ReportGeneration, AssistantComplexityLevel.Comprehensive, 25, "high", false)]
    public void Router_ClassifiesTableQuestions_WithExpectedBudgetAndStrength(
        string question,
        AssistantIntentKind expectedIntent,
        AssistantComplexityLevel expectedLevel,
        int expectedRounds,
        string expectedEffort,
        bool expectedBypass)
    {
        var config = new AiModelConfig { ModelName = "qwen-128k", ReasoningEffort = AiModelConfig.DefaultReasoningEffort };
        var router = new AssistantModelRouter();
        var plan = router.Plan(question, config);

        Assert.Equal(expectedIntent, plan.Intent.Kind);
        Assert.Equal(expectedLevel, plan.Complexity.Level);
        Assert.Equal(expectedRounds, plan.MaxToolRounds);
        Assert.Equal(expectedEffort, plan.ReasoningEffort);
        Assert.Equal(expectedBypass, plan.BypassModel);
        Assert.Equal(expectedRounds, AssistantToolBudget.For(question));
        Assert.True(plan.TotalTimeout > TimeSpan.Zero);
    }

    [Fact]
    public void IntentRouter_HandlesEmptyAndMemoryCommands()
    {
        Assert.Equal(AssistantIntentKind.Unknown, AssistantIntentRouter.Route("").Kind);
        Assert.Equal(AssistantIntentKind.Unknown, AssistantIntentRouter.Route("   ").Kind);
        Assert.Equal(AssistantIntentKind.MemoryCommand,
            AssistantIntentRouter.Route("持续关注3号设备的夹具报警").Kind);
        Assert.False(AssistantIntentRouter.Route("记住我喜欢看柱状图").Deterministic);
    }

    // ──────────── 模型路由：按模型能力设置上下文、尊重显式思考强度 ────────────

    [Fact]
    public void ModelRouter_UsesConfiguredContextWindow_AndRespectsExplicitEffort()
    {
        var router = new AssistantModelRouter();
        var config = new AiModelConfig
        {
            ModelName = "unknown-model",
            ContextTokens = 128 * 1024,
            ReasoningEffort = AiModelConfig.DefaultReasoningEffort,
        };

        var plan = router.Plan("为什么今天产量下降", config);
        Assert.Equal(128 * 1024, plan.TokenBudget.ContextTokens);
        Assert.Equal(128 * 1024 - AssistantPrompt.ReservedReplyTokens, plan.TokenBudget.MaxInputTokens);
        Assert.Equal("medium", plan.ReasoningEffort);
        Assert.Equal(AssistantExecutionMode.MediumReasoning, plan.Mode);
        Assert.Equal("medium", plan.Complexity.ReasoningEffort);

        config.ReasoningEffort = "low";
        var explicitPlan = router.Plan("分析过去30天故障", config);
        Assert.Equal("low", explicitPlan.ReasoningEffort);

        var inferred = router.Plan("今天OEE怎么样", new AiModelConfig { ModelName = "qwen4-35b-a3b-256k" });
        Assert.Equal(256 * 1024, inferred.TokenBudget.ContextTokens);
        Assert.Equal(AssistantExecutionMode.LocalCalculation, inferred.Mode);

        // 单次请求总耗时限制：复杂度越高允许的时间越长，且可被外部覆盖。
        Assert.True(router.Plan("今天产量多少", config).TotalTimeout < router.Plan("综合设备改善报告", config).TotalTimeout);
        Assert.Equal(TimeSpan.FromMilliseconds(250), router.Plan("今天产量多少", config, timeoutOverride: TimeSpan.FromMilliseconds(250)).TotalTimeout);
    }

    [Fact]
    public void TokenBudget_MatchesModelCapability_AndKeepsReservedReply()
    {
        var big = AssistantTokenBudget.ForModel(256 * 1024);
        Assert.Equal(256 * 1024, big.ContextTokens);
        Assert.Equal(AssistantPrompt.ReservedReplyTokens, big.ReservedReplyTokens);
        Assert.Equal(256 * 1024 - AssistantPrompt.ReservedReplyTokens, big.MaxInputTokens);

        var local = AssistantTokenBudget.ForEndpoint(new LlmEndpoint(new Uri("http://127.0.0.1:9/")));
        Assert.Equal(DefaultLocalContext(), local.ContextTokens);
        Assert.Equal(local.MaxInputTokens, AssistantPrompt.InputBudget(new LlmEndpoint(new Uri("http://127.0.0.1:9/"))));

        var unknown = AssistantTokenBudget.ForConfig(new AiModelConfig { ModelName = "unknown-model" });
        Assert.Equal(AiModelConfig.DefaultContextTokens, unknown.ContextTokens);

        // 上下文很小时仍保留正数输入预算，不会被预留回复挤成负数。
        var tiny = AssistantTokenBudget.ForModel(2048);
        Assert.True(tiny.MaxInputTokens > 0);
        Assert.True(tiny.MaxOutputTokens > 0);
    }

    private static int DefaultLocalContext() => AssistantPrompt.LocalContextTokens;

    // ──────────── 查询缓存：相同参数复用、过期失效、实时结果短缓存 ────────────

    [Fact]
    public void QueryCache_NormalizesArguments_HitsAndExpires()
    {
        var now = new DateTime(2026, 12, 23, 10, 0, 0);
        var cache = new AssistantQueryCache();
        const string tool = "query_output";

        Assert.False(cache.TryGet(tool, """{"period":"今天","device":"3号设备"}""", now, out _));
        Assert.Equal(1, cache.Misses);

        cache.Set(tool, """{"period":"今天","device":"3号设备"}""", null, now, "合格 10 件", TimeSpan.FromSeconds(30));
        // 参数键顺序和空白不同，但语义相同，应命中同一缓存。
        Assert.True(cache.TryGet(tool, """{ "device" : "3号设备", "period" : "今天" }""", null, now.AddSeconds(10), out var hit));
        Assert.Equal("合格 10 件", hit);
        Assert.Equal(1, cache.Hits);

        // 超过有效期后失效，避免使用过期结论。
        Assert.False(cache.TryGet(tool, """{"period":"今天","device":"3号设备"}""", null, now.AddSeconds(31), out _));
        Assert.Equal(2, cache.Misses);

        // 实时类工具只缓存 5 秒。
        Assert.Equal(TimeSpan.FromSeconds(5), AssistantQueryCache.TtlFor("list_runtime"));
        Assert.Equal(TimeSpan.FromSeconds(5), AssistantQueryCache.TtlFor("list_alarms"));
        Assert.Equal(TimeSpan.FromSeconds(30), AssistantQueryCache.TtlFor("query_output"));
        Assert.False(AssistantQueryCache.IsCacheable("save_memory"));
        Assert.False(AssistantQueryCache.IsCacheable("render_chart"));
        Assert.True(AssistantQueryCache.IsCacheable("query_oee"));
        Assert.True(AssistantQueryCache.IsCacheable("list_alarms"));
        Assert.True(AssistantQueryCache.IsCacheable("read_export"));
    }

    // ──────────── 相同参数重复工具调用：识别并终止 ────────────

    [Fact]
    public async Task DuplicateToolCall_WithSameArguments_IsDetectedAndStopsFurtherTools()
    {
        var broker = new CountingBroker("报警 1 条。");
        var chat = new RepeatingToolChat("list_alarms", """{"period":"今天","device":"3号设备"}""");
        var metrics = new AssistantExecutionMetrics();
        var conversation = new AssistantConversation(chat, broker, metrics: metrics);

        var audit = await conversation.AskAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/"), "sk-test", "test-model"),
            "分析最近报警情况",
            null,
            "3号设备",
            _ => { },
            new List<string>(),
            CancellationToken.None);

        Assert.Equal(1, broker.Calls);
        Assert.Equal(1, audit.DuplicateToolCalls);
        Assert.Equal(1, audit.ToolCalls);
        Assert.Contains(chat.ToolMessages, message => message.Contains("重复工具调用", StringComparison.Ordinal));
        // 重复调用之后不再提供工具，模型被要求直接回答。
        Assert.True(chat.SawToolsDisabled);
        Assert.NotNull(metrics.Latest);
        Assert.Equal(1, metrics.Latest!.DuplicateToolCalls);
        Assert.Equal(1, metrics.Latest.ToolCalls);
        Assert.True(metrics.Latest.MaxRounds >= 1);
    }

    [Fact]
    public async Task DifferentToolArguments_AreNotTreatedAsDuplicate()
    {
        var broker = new CountingBroker("其他结果。");
        var chat = new ChangingToolChat("list_alarms");
        var conversation = new AssistantConversation(chat, broker);

        var audit = await conversation.AskAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/"), "sk-test", "test-model"),
            "今天有哪些报警",
            null,
            null,
            _ => { },
            new List<string>(),
            CancellationToken.None);

        Assert.Equal(0, audit.DuplicateToolCalls);
        Assert.Equal(AssistantToolBudget.For("今天有哪些报警"), broker.Calls);
    }

    // ──────────── 单次请求总耗时限制 & 可随时取消 ────────────

    [Fact]
    public async Task RequestTimeout_StopsSlowModel_AndRecordsTimedOutMetric()
    {
        var metrics = new AssistantExecutionMetrics();
        var conversation = new AssistantConversation(
            new HangingChat(),
            new CountingBroker("结果"),
            metrics: metrics,
            requestTimeout: TimeSpan.FromMilliseconds(80));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<TimeoutException>(() => conversation.AskAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/"), "sk-test", "test-model"),
            "分析过去30天故障",
            null,
            null,
            _ => { },
            new List<string>(),
            CancellationToken.None));

        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < 3000, $"超时终止耗时 {watch.ElapsedMilliseconds}ms");
        var record = metrics.Latest;
        Assert.NotNull(record);
        Assert.True(record!.TimedOut);
        Assert.False(record.Cancelled);
        Assert.Equal(nameof(TimeoutException), record.Error);
    }

    [Fact]
    public async Task ExternalCancellation_StopsComplexTaskImmediately_AndDoesNotCountAsTimeout()
    {
        var metrics = new AssistantExecutionMetrics();
        var conversation = new AssistantConversation(new HangingChat(), new CountingBroker("结果"), metrics: metrics);
        using var cancellation = new CancellationTokenSource();
        cancellation.CancelAfter(40);
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversation.AskAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/"), "sk-test", "test-model"),
            "综合设备改善报告",
            null,
            null,
            _ => { },
            new List<string>(),
            cancellation.Token));

        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < 3000, $"取消耗时 {watch.ElapsedMilliseconds}ms");
        var record = metrics.Latest;
        Assert.NotNull(record);
        Assert.True(record!.Cancelled);
        Assert.False(record.TimedOut);
    }

    // ──────────── 每次请求记录耗时、调用次数与 Token 用量 ────────────

    [Fact]
    public async Task ExecutionMetrics_RecordElapsedModelCallsToolCallsAndTokenUsage()
    {
        var broker = new CountingBroker("合格 10 件，不良 0 件。");
        var chat = new OnceToolChat("query_output", """{"period":"今天"}""");
        var metrics = new AssistantExecutionMetrics();
        var conversation = new AssistantConversation(chat, broker, metrics: metrics);

        var audit = await conversation.AskAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/"), "sk-test", "test-model"),
            "今天的产量",
            null,
            null,
            _ => { },
            new List<string>(),
            CancellationToken.None);

        Assert.Equal(2, audit.ModelCalls);
        Assert.Equal(1, audit.ToolCalls);
        Assert.True(audit.PromptTokens > 0);
        Assert.True(audit.CompletionTokens > 0);
        Assert.Equal(audit.PromptTokens + audit.CompletionTokens, audit.TotalTokens);
        Assert.Equal("production", audit.Intent);
        Assert.False(string.IsNullOrEmpty(audit.Route));

        var record = metrics.Latest;
        Assert.NotNull(record);
        Assert.Equal(audit.RequestId, record!.RequestId);
        Assert.Equal(2, record.ModelCalls);
        Assert.Equal(1, record.ToolCalls);
        Assert.Equal(audit.PromptTokens, record.PromptTokens);
        Assert.Equal(audit.CompletionTokens, record.CompletionTokens);
        Assert.Equal(record.PromptTokens + record.CompletionTokens, record.TotalTokens);
        Assert.True(record.ElapsedMs >= 0);
        Assert.True(record.MaxRounds >= 1);

        var summary = metrics.Summary();
        Assert.Equal(1, summary.Count);
        Assert.Equal(2, summary.ModelCalls);
        Assert.Equal(1, summary.ToolCalls);
        Assert.Equal(record.TotalTokens, summary.TotalTokens);
    }

    [Fact]
    public void ExecutionMetrics_KeepsBoundedRecentRecords_AndSummarizes()
    {
        var metrics = new AssistantExecutionMetrics(capacity: 2);
        for (var i = 0; i < 3; i++)
        {
            metrics.Record(new AssistantExecutionRecord(
                "r" + i, "model", "production", "Simple", "model", false, false, false,
                i + 1, 0, 1, 1, 1, 0, 0, 10, 5, null));
        }

        Assert.Equal(2, metrics.Recent().Count);
        Assert.Equal(2, metrics.Summary().Count);
        Assert.Equal(2, metrics.Summary().ModelCalls);
        Assert.Equal(2, metrics.Summary().ToolCalls);
        Assert.Equal(30, metrics.Summary().TotalTokens);
        Assert.Equal(2.5, metrics.Summary().AverageElapsedMs);
        Assert.Equal(5, metrics.Summary().TotalElapsedMs);
    }

    // ──────────── 简单产量查询完全绕过大模型，本地响应 < 500ms ────────────

    [Fact]
    public async Task SimpleProductionQuery_BypassesModel_AndAnswersLocally()
    {
        var chat = new CountingChat();
        var engine = new FixedQueryEngine("今天合格 10 件，不良 0 件。");
        var metrics = new AssistantExecutionMetrics();
        var vm = new AssistantViewModel(
            chat,
            new AssistantContextStore(() => null),
            settings: RemoteSettings(),
            localQuery: engine,
            metrics: metrics);
        vm.Draft = "今天产量多少";

        var watch = Stopwatch.StartNew();
        await vm.SendCommand.ExecuteAsync(null);
        watch.Stop();

        Assert.Equal(0, chat.Calls);
        Assert.Equal(1, engine.Calls);
        Assert.Equal(2, vm.Messages.Count);
        Assert.Equal("今天合格 10 件，不良 0 件。", vm.Messages[1].Text);
        Assert.True(watch.ElapsedMilliseconds < 500, $"本地简单查询耗时 {watch.ElapsedMilliseconds}ms，应小于 500ms");

        var record = metrics.Latest;
        Assert.NotNull(record);
        Assert.True(record!.BypassedModel);
        Assert.Equal(0, record.ModelCalls);
        Assert.Equal(0, record.PromptTokens + record.CompletionTokens);
        Assert.False(string.IsNullOrEmpty(record.Route));
    }

    [Fact]
    public async Task UnrecognizedLocalQuestion_FallsBackToModel()
    {
        var chat = new CountingChat();
        var engine = new FixedQueryEngine(Strings.Assistant_Unrecognized);
        var vm = new AssistantViewModel(
            chat,
            new AssistantContextStore(() => null),
            settings: RemoteSettings(),
            localQuery: engine);
        vm.Draft = "今天产量多少";

        await vm.SendCommand.ExecuteAsync(null);

        Assert.Equal(1, chat.Calls);
        Assert.Equal("模型回答", vm.Messages[1].Text);
    }

    [Fact]
    public async Task Conversation_AppliesRoutedReasoningEffort_WhenEndpointIsAutoMax()
    {
        var chat = new CapturingEndpointChat();
        var conversation = new AssistantConversation(chat, tools: null);

        var remoteMax = new LlmEndpoint(
            new Uri("http://127.0.0.1:9/"),
            ModelName: "qwen-128k",
            ContextTokens: 128 * 1024,
            ReasoningEffort: AiModelConfig.DefaultReasoningEffort);

        await conversation.AskAsync(
            remoteMax,
            "昨天和今天产量对比",
            null,
            null,
            _ => { },
            new List<string>(),
            CancellationToken.None);

        Assert.Equal("low", chat.LastEndpoint?.ReasoningEffort);

        // 本地端点未设置 ReasoningEffort（null）时保持不发送，不强行覆盖。
        var localNull = new LlmEndpoint(new Uri("http://127.0.0.1:9/"));
        await conversation.AskAsync(
            localNull,
            "昨天和今天产量对比",
            null,
            null,
            _ => { },
            new List<string>(),
            CancellationToken.None);

        Assert.Null(chat.LastEndpoint?.ReasoningEffort);
    }

    [Fact]
    public void QueryCache_InvalidatesByDeviceAndAfterAction()
    {
        var cache = new AssistantQueryCache();
        var now = new DateTime(2026, 12, 28, 10, 0, 0);

        cache.Set("list_work_orders", "{}", "1号注塑机", now, "wo-1");
        cache.Set("query_output", "{\"device\":\"2号冲床\"}", "2号冲床", now, "out-2");
        cache.Set("read_manual", "{\"topic\":\"安全\"}", null, now, "manual");

        var removedDevice = cache.InvalidateDevice("2号冲床");
        // 2号冲床 + 全局无设备过滤的 read_manual 会被清理，1号注塑机保留
        Assert.Equal(2, removedDevice);
        Assert.True(cache.TryGet("list_work_orders", "{}", "1号注塑机", now.AddSeconds(1), out _));
        Assert.False(cache.TryGet("query_output", "{\"device\":\"2号冲床\"}", "2号冲床", now.AddSeconds(1), out _));

        cache.Set("read_manual", "{\"topic\":\"保养\"}", "3号机床", now, "manual-3");
        var removedAction = cache.InvalidateAfterAction("create_maintenance_task", "1号注塑机");
        Assert.Equal(1, removedAction);
        Assert.False(cache.TryGet("list_work_orders", "{}", "1号注塑机", now.AddSeconds(1), out _));
        Assert.True(cache.TryGet("read_manual", "{\"topic\":\"保养\"}", "3号机床", now.AddSeconds(1), out _));
        Assert.Equal(3, cache.Invalidations);
    }

    private static AppSettings RemoteSettings()
    {
        var settings = new AppSettings();
        settings.AiModel.Enabled = true;
        settings.AiModel.EndpointUrl = "http://127.0.0.1:9/";
        settings.AiModel.ApiKey = "test-key";
        settings.AiModel.ModelName = "test-model";
        return settings;
    }

    // ──────────── 测试替身 ────────────

    private sealed class CapturingEndpointChat : ILocalLlamaChatClient
    {
        public LlmEndpoint? LastEndpoint { get; private set; }

        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => Task.FromResult("已对比。");

        public async IAsyncEnumerable<string> StreamAsync(
            LlmEndpoint endpoint,
            string system,
            string user,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return "已对比。";
            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint,
            IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools,
            bool allowTools,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            LastEndpoint = endpoint;
            yield return new AssistantChatDelta("已对比。", null);
            await Task.CompletedTask;
        }
    }

    private sealed class CountingBroker : IAssistantToolBroker
    {
        private readonly string _reply;

        public CountingBroker(string reply) => _reply = reply;

        public int Calls { get; private set; }

        public IReadOnlyList<AssistantToolSpec> Tools => AssistantToolCatalog.All;

        public string Execute(
            string name,
            string argumentsJson,
            DateTime now,
            string? selectedDeviceName,
            string userQuestion,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return _reply;
        }
    }

    private sealed class FixedQueryEngine : IAssistantQueryEngine
    {
        private readonly string _answer;

        public FixedQueryEngine(string answer) => _answer = answer;

        public int Calls { get; private set; }

        public string Answer(DateTime now, string question, string? selectedDeviceName, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return _answer;
        }
    }

    private sealed class RepeatingToolChat : ILocalLlamaChatClient
    {
        private readonly string _tool;
        private readonly string _arguments;
        private int _calls;

        public RepeatingToolChat(string tool, string arguments)
        {
            _tool = tool;
            _arguments = arguments;
        }

        public List<string> ToolMessages { get; } = [];

        public bool SawToolsDisabled { get; private set; }

        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => Task.FromResult("查到了。");

        public async IAsyncEnumerable<string> StreamAsync(
            LlmEndpoint endpoint,
            string system,
            string user,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return "查到了。";
            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint,
            IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools,
            bool allowTools,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            _calls++;
            var lastTool = messages.LastOrDefault(message => message.Role == "tool")?.Content;
            if (lastTool != null)
                ToolMessages.Add(lastTool);
            if (!allowTools)
            {
                SawToolsDisabled = true;
                yield return new AssistantChatDelta("查到了。", null);
                yield break;
            }

            yield return new AssistantChatDelta(null, [new AssistantToolCall("c" + _calls, _tool, _arguments)]);
            await Task.CompletedTask;
        }
    }

    private sealed class ChangingToolChat : ILocalLlamaChatClient
    {
        private readonly string _tool;
        private int _calls;

        public ChangingToolChat(string tool) => _tool = tool;

        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => Task.FromResult("查到了。");

        public async IAsyncEnumerable<string> StreamAsync(
            LlmEndpoint endpoint,
            string system,
            string user,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return "查到了。";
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
                yield return new AssistantChatDelta("查到了。", null);
                yield break;
            }

            yield return new AssistantChatDelta(null,
                [new AssistantToolCall("c" + _calls, _tool, $"{{\"period\":\"今天\",\"device\":\"d{_calls++}\"}}")]);
            await Task.CompletedTask;
        }
    }

    private sealed class OnceToolChat : ILocalLlamaChatClient
    {
        private readonly string _tool;
        private readonly string _arguments;
        private int _calls;

        public OnceToolChat(string tool, string arguments)
        {
            _tool = tool;
            _arguments = arguments;
        }

        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => Task.FromResult("合格 10 件。");

        public async IAsyncEnumerable<string> StreamAsync(
            LlmEndpoint endpoint,
            string system,
            string user,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return "合格 10 件。";
            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint,
            IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools,
            bool allowTools,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var hasTool = messages.Any(message => message.Role == "tool");
            if (hasTool || !allowTools)
            {
                yield return new AssistantChatDelta("合格 10 件。", null);
                yield break;
            }

            _calls++;
            yield return new AssistantChatDelta(null, [new AssistantToolCall("c" + _calls, _tool, _arguments)]);
            await Task.CompletedTask;
        }
    }

    private sealed class HangingChat : ILocalLlamaChatClient
    {
        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => Task.FromResult("");

        public async IAsyncEnumerable<string> StreamAsync(
            LlmEndpoint endpoint,
            string system,
            string user,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public async IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint,
            IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools,
            bool allowTools,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            yield break;
        }
    }

    private sealed class CountingChat : ILocalLlamaChatClient
    {
        public int Calls { get; private set; }

        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult("模型回答");
        }

        public async IAsyncEnumerable<string> StreamAsync(
            LlmEndpoint endpoint,
            string system,
            string user,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Calls++;
            yield return "模型回答";
            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint,
            IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools,
            bool allowTools,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Calls++;
            yield return new AssistantChatDelta("模型回答", null);
            await Task.CompletedTask;
        }
    }
}
