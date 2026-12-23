using MainAPP.Resources;

namespace MainAPP.Services;

public enum AssistantComplexityLevel
{
    Simple,
    Light,
    Low,
    Medium,
    High,
    Comprehensive,
}

/// <summary>问题的复杂度评估结果：决定最大工具轮次、默认思考强度与是否可走本地快速路径。</summary>
public sealed record AssistantComplexity(
    AssistantComplexityLevel Level,
    int Score,
    int MaxToolRounds,
    string ReasoningEffort,
    string Reason);

/// <summary>
/// 按问题内容评估任务复杂度（P1-07）：
/// 产量/状态 1 轮；OEE 2 轮；对比 4 轮；为什么 8 轮；历史故障分析 15 轮；综合改善报告 25 轮。
/// 规则确定且无外部依赖，便于路由缓存与单元测试。
/// </summary>
public static class AssistantComplexityEvaluator
{
    public const int MaxRounds = AssistantConversation.MaxToolRounds;

    public static AssistantComplexity Evaluate(
        string? question,
        AssistantIntentKind? intentKind = null,
        int distinctToolKinds = 0)
    {
        var text = (question ?? "").Trim();
        var intent = intentKind ?? AssistantIntentRouter.Route(text).Kind;
        var longHistory = ContainsAny(text, AssistantRoutingVocabulary.LongHistoryKeywords);
        var veryLongHistory = ContainsAny(text, AssistantRoutingVocabulary.VeryLongHistoryKeywords);
        var report = intent == AssistantIntentKind.ReportGeneration
            || ContainsAny(text, AssistantRoutingVocabulary.ReportKeywords);
        var rootCause = intent == AssistantIntentKind.RootCause
            || ContainsAny(text, AssistantRoutingVocabulary.RootCauseKeywords);
        var faultAnalysis = intent == AssistantIntentKind.FaultAnalysis
            || (ContainsAny(text, AssistantRoutingVocabulary.FaultKeywords)
                && ContainsAny(text, AssistantRoutingVocabulary.AnalysisKeywords));
        var comparison = intent == AssistantIntentKind.Comparison
            || ContainsAny(text, AssistantRoutingVocabulary.ComparisonKeywords);
        var simpleIntent = intent is AssistantIntentKind.ProductionQuery or AssistantIntentKind.DeviceStatus;

        AssistantComplexity result;
        if (report)
            result = Make(AssistantComplexityLevel.Comprehensive, 6, "high", "report");
        else if (faultAnalysis && longHistory)
            result = Make(AssistantComplexityLevel.High, 5, "high", "long_history_fault");
        else if (rootCause)
            result = Make(AssistantComplexityLevel.Medium, 4, "medium", "root_cause");
        else if (faultAnalysis)
            result = Make(AssistantComplexityLevel.Medium, 4, "medium", "fault_analysis");
        else if (veryLongHistory && !comparison)
            result = Make(AssistantComplexityLevel.High, 5, "high", "long_history");
        else if (comparison)
            result = Make(AssistantComplexityLevel.Low, 3, "low", "comparison");
        else if (intent == AssistantIntentKind.OeeQuery)
            result = longHistory
                ? Make(AssistantComplexityLevel.Low, 3, "low", "oee_long_history")
                : Make(AssistantComplexityLevel.Light, 2, "low", "oee");
        else if (simpleIntent)
            result = Make(AssistantComplexityLevel.Simple, 1, "none", "simple_local");
        else
            result = Make(AssistantComplexityLevel.Low, 2, "low", "general");

        if (distinctToolKinds >= 4)
            result = AtLeast(result, AssistantComplexityLevel.High, "many_tools");
        else if (distinctToolKinds >= 2)
            result = AtLeast(result, AssistantComplexityLevel.Medium, "multi_tools");

        return result;
    }

    public static int MaxToolRoundsFor(string? question, int distinctToolKinds = 0)
        => Evaluate(question, distinctToolKinds: distinctToolKinds).MaxToolRounds;

    public static AssistantComplexityLevel LevelOf(int maxRounds) => maxRounds switch
    {
        <= 1 => AssistantComplexityLevel.Simple,
        <= 2 => AssistantComplexityLevel.Light,
        <= 4 => AssistantComplexityLevel.Low,
        <= 8 => AssistantComplexityLevel.Medium,
        <= 15 => AssistantComplexityLevel.High,
        _ => AssistantComplexityLevel.Comprehensive,
    };

    private static AssistantComplexity Make(AssistantComplexityLevel level, int score, string effort, string reason)
        => new(level, score, RoundsFor(level), effort, reason);

    private static int RoundsFor(AssistantComplexityLevel level) => level switch
    {
        AssistantComplexityLevel.Simple => 1,
        AssistantComplexityLevel.Light => 2,
        AssistantComplexityLevel.Low => 4,
        AssistantComplexityLevel.Medium => 8,
        AssistantComplexityLevel.High => 15,
        _ => 25,
    };

    private static AssistantComplexity AtLeast(AssistantComplexity current, AssistantComplexityLevel minimum, string reason)
    {
        if (current.Level >= minimum)
            return current;
        var level = minimum;
        var effort = level switch
        {
            AssistantComplexityLevel.High or AssistantComplexityLevel.Comprehensive => "high",
            AssistantComplexityLevel.Medium => "medium",
            _ => current.ReasoningEffort,
        };
        return new AssistantComplexity(level, current.Score + 1, RoundsFor(level), effort, reason);
    }

    private static bool ContainsAny(string text, IReadOnlyList<string> words)
        => words.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
}
