using System.Globalization;
using System.Text;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>
/// 把证据库转成三样东西：给模型看的带编号事实清单、给回答用的来源标注与交互入口、
/// 以及直接由证据生成的图表数据（保证图表与原始查询结果一致）。
/// </summary>
public static class AssistantEvidenceFormatter
{
    /// <summary>给模型的事实清单：每个数值都带证据编号、设备、指标、单位、时间窗与来源。</summary>
    public static string FormatFacts(AssistantEvidenceStore store)
    {
        if (store.IsEmpty)
            return AssistantEvidenceText.NoData;
        var lines = new List<string>();
        foreach (var item in store.All)
        {
            var window = $"{item.From:yyyy-MM-dd HH:mm}-{item.To:yyyy-MM-dd HH:mm}";
            lines.Add($"{item.EvidenceId} | {item.DeviceId} | {item.Metric} | {AssistantUnit.Format(item.Value, item.Unit)} | {window} | {item.Source}");
        }

        return string.Join("\n", lines);
    }

    /// <summary>基于命中的证据生成来源标注，去重后列出来源与证据编号。</summary>
    public static string FormatSource(IReadOnlyList<AssistantEvidence> matched)
    {
        if (matched.Count == 0)
            return "";
        var sources = matched.Select(item => item.Source).Distinct(StringComparer.Ordinal).ToList();
        var ids = matched.Select(item => item.EvidenceId).Distinct(StringComparer.Ordinal).ToList();
        return AssistantEvidenceText.SourcePrefix
            + string.Join("、", sources)
            + $"（{AssistantEvidenceText.EvidenceTag} {string.Join(",", ids)}）";
    }

    /// <summary>回答气泡底部的交互入口标记。</summary>
    public static string FormatActions()
        => $"[{AssistantEvidenceText.ViewRaw}] [{AssistantEvidenceText.ViewTrend}] [{AssistantEvidenceText.ContinueAnalyze}]";

    /// <summary>指标 key 的中文显示名。</summary>
    private static string MetricName(string metric)
        => AssistantEvidenceVocabulary.MetricDisplayNames.TryGetValue(metric, out var name) ? name : metric;

    /// <summary>校验通过时，为回答附上可追溯的来源与交互入口，用户可直接点开查看原始数据。</summary>
    public static string AppendVerifiedFooter(string answer, AssistantValidationResult result, AssistantEvidenceStore store)
    {
        if (store.IsEmpty || result.Matched.Count == 0)
            return answer;
        var source = FormatSource(result.Matched);
        return source.Length == 0
            ? answer
            : answer.TrimEnd() + "\n\n" + source + "\n" + FormatActions();
    }

    /// <summary>证据校验失败时，用证据库生成一条可靠的替代回答，而不是保留错误回答。</summary>
    public static string FormatVerifiedAnswer(AssistantValidationResult result, AssistantEvidenceStore store)
    {
        if (store.IsEmpty)
            return AssistantEvidenceText.NoData;
        var sb = new StringBuilder();
        sb.AppendLine(AssistantEvidenceText.ViolationPrefix);
        foreach (var item in store.All.GroupBy(x => x.DeviceId, StringComparer.Ordinal))
        {
            var facts = string.Join("，", item.Select(x =>
                $"{MetricName(x.Metric)} {AssistantUnit.Format(x.Value, x.Unit)}"));
            sb.AppendLine($"{store.DeviceDisplayName(item.Key)}：{facts}。");
        }

        var source = FormatSource(result.Matched.Count > 0 ? result.Matched : store.All);
        if (source.Length > 0)
            sb.AppendLine(source);
        sb.Append(FormatActions());
        return sb.ToString().TrimEnd();
    }

    /// <summary>把一条按时间排序的证据序列转成图表数据，数值直接取自证据，不做二次加工。</summary>
    public static (IReadOnlyList<string> Labels, IReadOnlyList<double> Values) FormatChart(
        IReadOnlyList<AssistantEvidence> orderedSeries)
    {
        var labels = orderedSeries.Select(item => item.From.ToString("HH:mm", CultureInfo.InvariantCulture)).ToList();
        var values = orderedSeries.Select(item => (double)item.Value).ToList();
        return (labels, values);
    }
}
