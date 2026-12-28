using Kanban.Collector.Core.Models;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class AssistantGoldenEvalTests
{
    [Theory]
    [InlineData("今天产量多少", AssistantIntentKind.ProductionQuery, true)]
    [InlineData("当前设备状态", AssistantIntentKind.DeviceStatus, true)]
    [InlineData("今天OEE怎么样", AssistantIntentKind.OeeQuery, false)]
    [InlineData("昨天和今天产量对比", AssistantIntentKind.Comparison, false)]
    [InlineData("为什么今天不良率上升", AssistantIntentKind.RootCause, false)]
    [InlineData("分析过去30天故障", AssistantIntentKind.FaultAnalysis, false)]
    [InlineData("生成本班交接班报告", AssistantIntentKind.ReportGeneration, false)]
    [InlineData("记住我喜欢看折线图", AssistantIntentKind.MemoryCommand, false)]
    public void Golden_IntentRouting_MatchesExpectedClassification(
        string question,
        AssistantIntentKind expectedKind,
        bool expectedBypass)
    {
        var router = new AssistantModelRouter();
        var config = new AiModelConfig { ModelName = "qwen-128k", ReasoningEffort = AiModelConfig.DefaultReasoningEffort };
        var plan = router.Plan(question, config);

        Assert.Equal(expectedKind, plan.Intent.Kind);
        Assert.Equal(expectedBypass, plan.BypassModel);
    }

    [Theory]
    [InlineData("今天产量和报警对比", AssistantIntentKind.Comparison, new[] { "query_output", "query_alarm_duration" })]
    [InlineData("查看设备知识库手册", AssistantIntentKind.Unknown, new[] { "search_knowledge" })]
    [InlineData("分析今天良率与不良原因", AssistantIntentKind.RootCause, new[] { "query_quality_overview" })]
    public void Golden_ToolSelector_IncludesDomainCriticalTools_Within16kBudget(
        string question,
        AssistantIntentKind intentKind,
        string[] expectedTools)
    {
        var intent = new AssistantIntent(intentKind, intentKind.ToString(), false, null, 1);
        var selection = AssistantToolSelector.Select(
            AssistantToolCatalog.All,
            question,
            intent,
            AssistantPrompt.MaxInputTokens);

        Assert.True(selection.SchemaTokens <= selection.BudgetTokens);
        var names = selection.Included.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var expected in expectedTools)
            Assert.Contains(expected, names);
    }

    [Fact]
    public void Golden_AnswerValidator_CatchesHallucinations_AndPassesGroundedClaims()
    {
        var now = new DateTime(2026, 12, 28, 14, 0, 0);
        var store = new AssistantEvidenceStore();
        store.RegisterDevice("dev-1", "注塑机A");
        store.RegisterDevice("dev-2", "冲床B");
        store.Add(new AssistantEvidence(
            "ev-1",
            "dev-1",
            AssistantMetric.Output,
            1200m,
            "件",
            now.AddHours(-6),
            now,
            "query_output",
            now));

        // 1. 有据可查的回答应通过
        var grounded = AssistantAnswerValidator.Validate("注塑机A今天产量 1200 件。", store, now);
        Assert.True(grounded.IsValid);

        // 2. 编造数值应被拦截
        var fabricated = AssistantAnswerValidator.Validate("注塑机A今天产量 9999 件。", store, now);
        Assert.False(fabricated.IsValid);
        Assert.Contains(fabricated.Violations, v => v.Kind == AssistantViolationKind.Fabricated);

        // 3. 跨设备张冠李戴应被拦截
        var crossDevice = AssistantAnswerValidator.Validate("冲床B今天产量 1200 件。", store, now);
        Assert.False(crossDevice.IsValid);
        Assert.Contains(crossDevice.Violations, v => v.Kind == AssistantViolationKind.CrossDevice);

        // 4. 无数据时禁止编造任何业务数值
        var emptyStore = new AssistantEvidenceStore();
        var noDataFabricated = AssistantAnswerValidator.Validate("今天产量为 500 件。", emptyStore, now);
        Assert.False(noDataFabricated.IsValid);
        Assert.Contains(noDataFabricated.Violations, v => v.Kind == AssistantViolationKind.NoData);
    }

    [Fact]
    public void Metrics_HealthSummary_ComputesRatesAccurately()
    {
        var metrics = new AssistantExecutionMetrics();
        metrics.Record(new AssistantExecutionRecord(
            "r1", "local", "ProductionQuery", "Simple", "local:deterministic",
            BypassedModel: true, Cancelled: false, TimedOut: false,
            ElapsedMs: 12, Rounds: 0, MaxRounds: 1, ModelCalls: 0, ToolCalls: 0,
            DuplicateToolCalls: 0, CacheHits: 1, PromptTokens: 0, CompletionTokens: 0, Error: null));
        metrics.Record(new AssistantExecutionRecord(
            "r2", "qwen", "RootCause", "Medium", "model",
            BypassedModel: false, Cancelled: false, TimedOut: false,
            ElapsedMs: 800, Rounds: 2, MaxRounds: 8, ModelCalls: 2, ToolCalls: 2,
            DuplicateToolCalls: 0, CacheHits: 1, PromptTokens: 1000, CompletionTokens: 200, Error: null));

        var health = metrics.GetHealthSummary();
        Assert.Equal(2, health.TotalRequests);
        Assert.Equal(2, health.SucceededRequests);
        Assert.Equal(1.0, health.SuccessRate, 3);
        Assert.Equal(0.5, health.LocalBypassRate, 3);
        Assert.Equal(2, health.CacheHits);
        Assert.Equal(406.0, health.AverageElapsedMs, 1);
        Assert.Equal(600.0, health.AverageTokensPerRequest, 1);
    }
}
