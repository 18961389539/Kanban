using Kanban.Collector.Core.Models;

namespace MainAPP.Services;

public enum AssistantExecutionMode
{
    LocalDeterministic,
    LocalCalculation,
    LowReasoning,
    MediumReasoning,
    HighReasoning,
}

/// <summary>一次问答的路由计划：执行方式、最大工具轮次、思考强度、总超时与 token 预算。</summary>
public sealed record AssistantRoutePlan(
    AssistantIntent Intent,
    AssistantComplexity Complexity,
    AssistantExecutionMode Mode,
    int MaxToolRounds,
    string ReasoningEffort,
    bool BypassModel,
    TimeSpan TotalTimeout,
    AssistantTokenBudget TokenBudget,
    string? LocalTool,
    string ModelName,
    string RouteName)
{
    public AssistantExecutionRecord ToMetricBase(string requestId, long elapsedMs)
        => new(
            requestId,
            ModelName,
            Intent.Name,
            Complexity.Level.ToString(),
            RouteName,
            BypassModel,
            false,
            false,
            elapsedMs,
            0,
            MaxToolRounds,
            0,
            0,
            0,
            0,
            0,
            0,
            null);
}

/// <summary>
/// 模型路由（P1-07）：按问题意图与复杂度决定走本地确定性查询、轻量解释还是不同思考强度的模型调用；
/// 同时按实际模型上下文能力计算 token 预算、设置单次请求总耗时限制与最大工具轮次。
/// </summary>
public sealed class AssistantModelRouter
{
    public const int SimpleTimeoutSeconds = 10;
    public const int LightTimeoutSeconds = 20;
    public const int LowTimeoutSeconds = 30;
    public const int MediumTimeoutSeconds = 60;
    public const int HighTimeoutSeconds = 120;
    public const int ComprehensiveTimeoutSeconds = 180;

    public const string LocalRouteName = "local:deterministic";
    public const string ModelRouteName = "model";

    public AssistantRoutePlan Plan(
        string? question,
        AiModelConfig? config,
        string? selectedDeviceName = null,
        TimeSpan? timeoutOverride = null)
    {
        var contextTokens = config?.EffectiveContextTokens ?? AiModelConfig.DefaultContextTokens;
        var configuredEffort = config?.EffectiveReasoningEffort;
        var modelName = string.IsNullOrWhiteSpace(config?.ModelName) ? "model" : config!.ModelName.Trim();
        return Build(question, selectedDeviceName, contextTokens, configuredEffort, modelName, timeoutOverride);
    }

    public AssistantRoutePlan Plan(
        string? question,
        LlmEndpoint endpoint,
        string? selectedDeviceName = null,
        TimeSpan? timeoutOverride = null)
    {
        var contextTokens = endpoint.ContextTokens > 0 ? endpoint.ContextTokens : AssistantPrompt.LocalContextTokens;
        var modelName = string.IsNullOrWhiteSpace(endpoint.ModelName) ? "local" : endpoint.ModelName.Trim();
        return Build(question, selectedDeviceName, contextTokens, endpoint.ReasoningEffort, modelName, timeoutOverride);
    }

    public static TimeSpan TimeoutFor(AssistantComplexityLevel level) => level switch
    {
        AssistantComplexityLevel.Simple => TimeSpan.FromSeconds(SimpleTimeoutSeconds),
        AssistantComplexityLevel.Light => TimeSpan.FromSeconds(LightTimeoutSeconds),
        AssistantComplexityLevel.Low => TimeSpan.FromSeconds(LowTimeoutSeconds),
        AssistantComplexityLevel.Medium => TimeSpan.FromSeconds(MediumTimeoutSeconds),
        AssistantComplexityLevel.High => TimeSpan.FromSeconds(HighTimeoutSeconds),
        _ => TimeSpan.FromSeconds(ComprehensiveTimeoutSeconds),
    };

    private static AssistantRoutePlan Build(
        string? question,
        string? selectedDeviceName,
        int contextTokens,
        string? configuredEffort,
        string modelName,
        TimeSpan? timeoutOverride)
    {
        var intent = AssistantIntentRouter.Route(question, selectedDeviceName);
        var complexity = AssistantComplexityEvaluator.Evaluate(question, intent.Kind);
        var bypass = intent.Deterministic && complexity.Level == AssistantComplexityLevel.Simple;
        var mode = ModeFor(complexity.Level, bypass);
        var effort = EffortFor(complexity, bypass, configuredEffort);
        var rounds = Math.Clamp(complexity.MaxToolRounds, 1, AssistantConversation.MaxToolRounds);
        var timeout = timeoutOverride ?? TimeoutFor(complexity.Level);
        var tokenBudget = AssistantTokenBudget.ForModel(contextTokens);
        var routeName = bypass ? LocalRouteName : ModelRouteName;
        return new AssistantRoutePlan(
            intent,
            complexity,
            mode,
            rounds,
            effort,
            bypass,
            timeout,
            tokenBudget,
            intent.LocalTool,
            modelName,
            routeName);
    }

    private static AssistantExecutionMode ModeFor(AssistantComplexityLevel level, bool bypass) => level switch
    {
        AssistantComplexityLevel.Simple => bypass ? AssistantExecutionMode.LocalDeterministic : AssistantExecutionMode.LowReasoning,
        AssistantComplexityLevel.Light => AssistantExecutionMode.LocalCalculation,
        AssistantComplexityLevel.Low => AssistantExecutionMode.LowReasoning,
        AssistantComplexityLevel.Medium => AssistantExecutionMode.MediumReasoning,
        _ => AssistantExecutionMode.HighReasoning,
    };

    private static string EffortFor(AssistantComplexity complexity, bool bypass, string? configuredEffort)
    {
        if (!string.IsNullOrWhiteSpace(configuredEffort))
        {
            var normalized = AiModelConfig.NormalizeEffort(configuredEffort);
            // 与旧设置兼容：默认 max 视为“自动按任务复杂度选择”，用户显式指定的其他档位始终尊重。
            if (!string.Equals(normalized, AiModelConfig.DefaultReasoningEffort, StringComparison.Ordinal))
                return normalized;
        }

        if (bypass)
            return "none";
        return complexity.ReasoningEffort;
    }
}
