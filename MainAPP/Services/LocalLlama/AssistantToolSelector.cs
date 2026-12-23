namespace MainAPP.Services;

/// <summary>
/// 工具集裁剪（P1-07 成本优化 + 上下文回归修复）。
///
/// 背景：工具目录已经膨胀到 60+ 个，全部工具的 schema 描述加起来接近 19K token，
/// 而本地 16K 上下文的输入预算只有 14K——schema 本身就超预算，
/// <see cref="AssistantPrompt.ShrinkTools"/> 会把每一条工具结果都截断成兜底文案，
/// 模型拿不到真实数据；同时每轮都携带全量 schema 也是纯粹的 token 浪费。
///
/// 策略：按问题意图挑出「够用」的工具子集，并保证子集的 schema 体积不超过输入预算的一部分。
/// 规则命中不到的通用工具（渲染图表、联网、写操作、记忆）始终保留，避免能力缺失。
/// </summary>
public static class AssistantToolSelector
{
    /// <summary>工具 schema 最多占输入预算的比例；剩下的留给对话与工具结果。</summary>
    public const double SchemaBudgetRatio = 0.45;

    /// <summary>即使一个问题很聚焦，也至少保留这么多个工具，避免过度裁剪。</summary>
    public const int MinTools = 4;

    /// <summary>裁剪结果：入选工具与被裁掉的工具。</summary>
    public sealed record Selection(
        IReadOnlyList<AssistantToolSpec> Included,
        IReadOnlyList<AssistantToolSpec> Excluded,
        int SchemaTokens,
        int BudgetTokens);

    /// <summary>
    /// 按问题与意图裁剪工具集。
    /// </summary>
    /// <param name="tools">候选工具（通常已按角色过滤）。</param>
    /// <param name="question">用户问题，用于关键词匹配。</param>
    /// <param name="intent">已识别的意图。</param>
    /// <param name="maxInputTokens">本次请求的输入预算。</param>
    public static Selection Select(
        IReadOnlyList<AssistantToolSpec> tools,
        string? question,
        AssistantIntent? intent,
        int maxInputTokens)
    {
        var candidates = tools ?? [];
        if (candidates.Count == 0)
            return new Selection([], [], 0, Math.Max(0, maxInputTokens));

        var budget = Math.Max(512, (int)(Math.Max(0, maxInputTokens) * SchemaBudgetRatio));
        var total = AssistantPrompt.EstimateTools(candidates);

        // 全量放得下就不裁剪，保持行为与旧版本一致。
        if (total <= budget)
            return new Selection(candidates, [], total, budget);

        var text = (question ?? "").Trim();
        var kind = intent?.Kind ?? AssistantIntentKind.Unknown;

        var scored = new List<(AssistantToolSpec Tool, int Score)>();
        foreach (var tool in candidates)
            scored.Add((tool, Score(tool, text, kind)));

        // 先按分数从高到低取；同分保持目录原顺序（稳定排序）。
        var ordered = scored
            .Select((item, index) => (item.Tool, item.Score, index))
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.index)
            .ToList();

        var included = new List<AssistantToolSpec>();
        var excluded = new List<AssistantToolSpec>();
        var used = 0;
        foreach (var (tool, _, _) in ordered)
        {
            var cost = AssistantPrompt.EstimateTools([tool]);
            if (used + cost <= budget || included.Count < MinTools)
            {
                included.Add(tool);
                used += cost;
            }
            else
            {
                excluded.Add(tool);
            }
        }

        // 保持目录原顺序，避免模型看到的工具顺序随机跳动。
        var order = candidates
            .Select((tool, index) => (tool, index))
            .ToDictionary(item => item.tool.Name, item => item.index, StringComparer.Ordinal);
        included = included.OrderBy(tool => order.TryGetValue(tool.Name, out var index) ? index : int.MaxValue).ToList();
        excluded = excluded.OrderBy(tool => order.TryGetValue(tool.Name, out var index) ? index : int.MaxValue).ToList();

        return new Selection(included, excluded, used, budget);
    }

    /// <summary>
    /// 给工具打相关性分数：分数越高越优先保留。
    /// 命中意图关键词、命中问题关键词、通用兜底工具都有分。
    /// </summary>
    private static int Score(AssistantToolSpec tool, string question, AssistantIntentKind kind)
    {
        var score = 0;
        var name = tool.Name ?? "";

        // 意图直接关联的工具：最优先保留。
        if (IntentTools(kind).Contains(name, StringComparer.Ordinal))
            score += 100;

        // 问题里点名了工具名或其关键字：保留。
        if (question.Length > 0 && name.Length > 0 && question.Contains(name, StringComparison.OrdinalIgnoreCase))
            score += 60;

        foreach (var (keyword, weight) in MainAPP.Resources.AssistantToolSelectionVocabulary.KeywordHints)
        {
            if (keyword.Length == 0 || question.Length == 0)
                continue;
            if (question.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                score += weight;
                if (name.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    score += weight;
            }
        }

        // 问题关键词直接指向的专用工具必须保留：否则质量、故障、知识库这类
        // 专业问题会因裁剪而失去专属工具，模型只能给出泛泛回答。
        foreach (var (keyword, tools) in MainAPP.Resources.AssistantToolSelectionVocabulary.KeywordToolHints)
        {
            if (keyword.Length == 0 || question.Length == 0)
                continue;
            if (!question.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (var toolName in tools)
            {
                if (string.Equals(toolName, name, StringComparison.Ordinal))
                    score += 200;
            }
        }

        // 通用兜底：图表渲染与联网在多数问题里都可能用到，给中等保底分。
        if (name is "render_chart" or "web_search" or "web_fetch")
            score += 30;

        return score;
    }

    /// <summary>意图 → 必留工具名。</summary>
    private static string[] IntentTools(AssistantIntentKind kind) => kind switch
    {
        AssistantIntentKind.ProductionQuery => ["query_output", "query_oee", "list_snapshots"],
        AssistantIntentKind.DeviceStatus => ["list_runtime", "list_status", "query_output"],
        AssistantIntentKind.OeeQuery => ["query_oee", "list_runtime", "query_output"],
        AssistantIntentKind.Comparison => ["query_output", "query_oee", "query_downtime", "list_snapshots"],
        AssistantIntentKind.RootCause => ["query_downtime", "query_alarm_duration", "list_alarms", "query_alarm_diagnosis", "list_runtime"],
        AssistantIntentKind.FaultAnalysis => ["list_alarms", "query_alarm_duration", "query_downtime", "list_runtime", "list_status"],
        AssistantIntentKind.ReportGeneration => ["query_output", "query_oee", "query_downtime", "list_work_orders", "save_analysis_report"],
        AssistantIntentKind.AlarmQuery => ["list_alarms", "query_alarm_duration", "list_status"],
        AssistantIntentKind.WorkOrderQuery => ["list_work_orders", "query_output"],
        AssistantIntentKind.QualityQuery =>
            ["list_defects", "query_output", "query_oee",
             "query_quality_overview", "query_inspections", "query_ncr",
             "analyze_defect_pareto", "analyze_quality_trend", "diagnose_defect_rate_rise"],
        AssistantIntentKind.WebLookup => ["web_search", "web_fetch"],
        AssistantIntentKind.ActionWrite => ["create_maintenance_order", "add_maintenance_note", "create_quality_investigation", "create_followup_task", "save_analysis_report"],
        AssistantIntentKind.MemoryCommand => ["save_memory", "follow_topic", "list_memories", "forget_memory"],
        _ => [],
    };

    /// <summary>问题关键词 → 额外加权工具。</summary>
    private static readonly (string Keyword, int Weight)[] KeywordHints =
        MainAPP.Resources.AssistantToolSelectionVocabulary.KeywordHints;
}
