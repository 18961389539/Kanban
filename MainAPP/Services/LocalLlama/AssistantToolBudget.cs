namespace MainAPP.Services;

/// <summary>
/// 按任务复杂度动态分配单次问答的工具调用轮次预算（P1-07）。
/// 简单确定性查询 1 轮；OEE 轻量解释 2 轮；对比 4 轮；为什么 8 轮；历史故障分析 15 轮；综合报告 25 轮。
/// 绝对上限仍由 <see cref="AssistantConversation.MaxToolRounds"/> 约束。
/// </summary>
public static class AssistantToolBudget
{
    public const int MinRounds = 1;

    public static int For(string? question, IReadOnlyCollection<string>? calledTools = null)
    {
        var distinct = calledTools?.Distinct(StringComparer.OrdinalIgnoreCase).Count() ?? 0;
        var rounds = AssistantComplexityEvaluator.Evaluate(question, distinctToolKinds: distinct).MaxToolRounds;
        // 兼容旧口径：至少有 MinRounds 轮，最多 MaxToolRounds 轮。
        return Math.Clamp(rounds, MinRounds, AssistantConversation.MaxToolRounds);
    }
}

/// <summary>一次问答的可审计摘要，供界面审计与问题定位使用。</summary>
public sealed record AssistantAskAudit(
    string RequestId,
    string? Model,
    int Rounds,
    int Budget,
    int ToolCalls,
    IReadOnlyList<string> ToolStatuses,
    int Regenerations,
    string Validation,
    long ElapsedMs,
    int ModelCalls = 0,
    int DuplicateToolCalls = 0,
    int CacheHits = 0,
    int PromptTokens = 0,
    int CompletionTokens = 0,
    bool TimedOut = false,
    bool BypassedModel = false,
    string? Route = null,
    string? Intent = null,
    string? Complexity = null)
{
    public int TotalTokens => PromptTokens + CompletionTokens;

    public string ToolResultSummary => ToolStatuses.Count == 0
        ? "none"
        : string.Join(",", ToolStatuses.GroupBy(status => status, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => $"{group.Key}:{group.Count()}"));
}
