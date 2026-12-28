namespace MainAPP.Services;

/// <summary>
/// 基于当前问答上下文生成 2-3 条零模型开销的推荐追问，帮助用户快速深入分析。
/// </summary>
public static class AssistantFollowUpPlanner
{
    public static IReadOnlyList<string> Suggest(
        string? question,
        string? answer,
        IReadOnlyList<string> toolsUsed,
        string? deviceName)
    {
        var q = (question ?? "").Trim();
        var a = (answer ?? "").Trim();
        if (q.Length == 0 && a.Length == 0)
            return [];

        var target = string.IsNullOrWhiteSpace(deviceName) ? "" : deviceName.Trim() + " ";
        var list = new List<string>(3);

        if (HasAny(toolsUsed, "query_alarms", "list_alarms") || ContainsAny(q, "报警", "故障", "停机"))
        {
            list.Add($"{target}这些报警的根本原因是什么？");
            list.Add($"{target}最近一次同类故障是如何处理的？");
            list.Add($"{target}当前是否需要安排维护任务？");
        }
        else if (HasAny(toolsUsed, "query_oee", "query_loss") || ContainsAny(q, "OEE", "oee", "损失", "效率"))
        {
            list.Add($"{target}拆解一下主要的时间与速度损失");
            list.Add($"{target}对比昨天同期的 OEE 变化");
            list.Add($"{target}给出可执行的改善建议");
        }
        else if (HasAny(toolsUsed, "query_quality", "diagnose_quality_rise") || ContainsAny(q, "良率", "不良", "质量", "缺陷"))
        {
            list.Add($"{target}主要不良类型集中在哪些时段？");
            list.Add($"{target}与最近工艺参数或换型是否有关？");
            list.Add($"{target}生成一份质量分析摘要");
        }
        else if (HasAny(toolsUsed, "query_output", "query_production") || ContainsAny(q, "产量", "产能", "件数", "节拍"))
        {
            list.Add($"{target}对比昨天同期产量");
            list.Add($"{target}查看今天报警与停机情况");
            list.Add($"{target}各小时产量趋势如何？");
        }
        else
        {
            list.Add($"{target}当前设备运行与报警状态如何？");
            list.Add($"{target}今天产量与达成率怎么样？");
        }

        return list
            .Where(item => !string.Equals(item, q, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .Take(3)
            .ToList();
    }

    private static bool HasAny(IReadOnlyList<string> tools, params string[] candidates)
        => tools.Any(t => candidates.Contains(t, StringComparer.OrdinalIgnoreCase));

    private static bool ContainsAny(string text, params string[] keywords)
        => keywords.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));
}
