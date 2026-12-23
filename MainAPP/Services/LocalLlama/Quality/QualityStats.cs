using Kanban.Collector.Core.Entities;
using Kanban.Contracts.Metrics;
using MainAPP.Resources;
using MainAPP.ViewModels;

namespace MainAPP.Services;

/// <summary>一条生产日志在窗口内的合格/不良增量（基于班次实例基线差分，与复盘页同口径）。</summary>
public readonly record struct ProductionIncrement(
    ProductionLog Log,
    int OkDelta,
    int NgDelta);

/// <summary>
/// P1-05 质量分析统计守护：样本量阈值、Wilson 置信区间、两比例 z 检验、构成变化（辛普森风险）检测。
/// 纯计算、无 IO、无中文文案；所有跨工具结论共用此单源，避免把统计相关直接当成故障原因。
/// </summary>
public static class QualityStats
{
    /// <summary>产线件数口径不良率的最小样本量（件）。</summary>
    public const int MinRateSamplePieces = 30;

    /// <summary>检验单口径的最小判定单数。</summary>
    public const int MinInspectionSamples = 5;

    /// <summary>Cpk 过程能力建议的最小测量值数（AIAG 参考值）。</summary>
    public const int MinCpkSamples = 30;

    /// <summary>报警前后单侧窗口最小样本量（件）。</summary>
    public const int MinAlarmWindowPieces = 20;

    /// <summary>双侧 95% 正态分位数。</summary>
    public const double Z95 = 1.959963984540054;

    /// <summary>Wilson 比例置信区间下界（小样本与极端比例下仍稳定）。</summary>
    public static double WilsonLow(int successes, int total)
        => Wilson(successes, total).Low;

    /// <summary>Wilson 比例置信区间上界。</summary>
    public static double WilsonHigh(int successes, int total)
        => Wilson(successes, total).High;

    public static (double Low, double High) Wilson(int successes, int total)
    {
        if (total <= 0)
            return (0, 1);
        var p = (double)successes / total;
        var z2 = Z95 * Z95;
        var denom = 1 + z2 / total;
        var center = (p + z2 / (2 * total)) / denom;
        var half = Z95 * Math.Sqrt(p * (1 - p) / total + z2 / (4 * total * total)) / denom;
        return (Math.Clamp(center - half, 0, 1), Math.Clamp(center + half, 0, 1));
    }

    /// <summary>
    /// 两比例双侧 z 检验（合并方差）。样本不足任一侧阈值时直接返回 false，避免小样本误报显著。
    /// </summary>
    public static bool IsSignificant(int ng1, int n1, int ng2, int n2,
        int minSample = MinRateSamplePieces)
    {
        if (n1 < minSample || n2 < minSample)
            return false;
        var p1 = (double)ng1 / n1;
        var p2 = (double)ng2 / n2;
        var pooled = (ng1 + ng2) / (double)(n1 + n2);
        var se = Math.Sqrt(pooled * (1 - pooled) * (1.0 / n1 + 1.0 / n2));
        if (se <= 0)
            return Math.Abs(p1 - p2) > 1e-9;
        return Math.Abs(p1 - p2) / se >= Z95;
    }

    /// <summary>
    /// 构成变化总变差距离（0~1）：0.5 × Σ|后期占比 − 前期占比|。
    /// 超过 0.15 提示可能存在辛普森悖论，需要分层复核。
    /// </summary>
    public static double MixShiftDistance(
        IReadOnlyDictionary<string, int> early,
        IReadOnlyDictionary<string, int> late)
    {
        var earlyTotal = early.Values.Sum();
        var lateTotal = late.Values.Sum();
        if (earlyTotal <= 0 || lateTotal <= 0)
            return 0;
        var keys = early.Keys.Union(late.Keys, StringComparer.Ordinal).ToList();
        var sum = 0.0;
        foreach (var key in keys)
        {
            var a = early.GetValueOrDefault(key) / (double)earlyTotal;
            var b = late.GetValueOrDefault(key) / (double)lateTotal;
            sum += Math.Abs(a - b);
        }
        return sum / 2;
    }

    public static QualityRateComparison Compare(
        QualityRateSlice early,
        QualityRateSlice late,
        IReadOnlyDictionary<string, int> earlyMix,
        IReadOnlyDictionary<string, int> lateMix)
        => new(early, late,
            (late.DefectRate - early.DefectRate) * 100,
            IsSignificant(early.Ng, early.Total, late.Ng, late.Total),
            MixShiftDistance(earlyMix, lateMix));

    /// <summary>
    /// 把含窗口前基线的生产日志按「班次实例基线差分」展开为逐条增量。
    /// 与 <see cref="ProductionReviewMetricsService.BuildProductionDeltas"/> 共用
    /// <see cref="HistoryQueryHelper.SplitShiftInstances"/> 与 <see cref="HistoryQueryHelper.ResolveInstanceBase"/>，
    /// 保证分组对比与日趋势总件数严格一致。
    /// <para>
    /// 关键：累计值是「设备 + 班次实例」级计数，必须<strong>先按设备分组</strong>再做实例差分。
    /// 多设备日志在同一时刻交错时，若直接整体切分实例，班次名交替会让每一行都被拆成独立实例，
    /// 差分恒为 0（产线件数全丢）。复盘页与产线查询页同样是按设备取数后再切实例，这里保持同源口径。
    /// </para>
    /// </summary>
    public static IReadOnlyList<ProductionIncrement> BuildIncrements(
        IReadOnlyList<ProductionLog> allLogs,
        DateTime from)
    {
        if (allLogs.Count == 0)
            return [];
        var winLogs = allLogs.Where(log => log.Timestamp >= from).ToList();
        if (winLogs.Count == 1)
        {
            var only = winLogs[0];
            return [new ProductionIncrement(only,
                Math.Max(0, only.OkProduction), Math.Max(0, only.NgProduction))];
        }

        var result = new List<ProductionIncrement>();
        foreach (var deviceLogs in allLogs.GroupBy(log => log.DeviceId ?? "", StringComparer.Ordinal))
        {
            var groups = HistoryQueryHelper.SplitShiftInstances(
                deviceLogs.OrderBy(log => log.Timestamp).ToList());
            foreach (var group in groups)
            {
                var winPart = group.Where(log => log.Timestamp >= from).ToList();
                if (winPart.Count == 0)
                    continue;
                var baseRec = HistoryQueryHelper.ResolveInstanceBase(group, winPart, from);
                for (var index = 0; index < group.Count; index++)
                {
                    var current = group[index];
                    if (current.Timestamp < from)
                        continue;
                    int okDelta, ngDelta;
                    if (ReferenceEquals(current, winPart[0]))
                    {
                        okDelta = Math.Max(0, current.OkProduction - baseRec.OkProduction);
                        ngDelta = Math.Max(0, current.NgProduction - baseRec.NgProduction);
                    }
                    else
                    {
                        var previous = group[index - 1];
                        okDelta = Math.Max(0, current.OkProduction - previous.OkProduction);
                        ngDelta = Math.Max(0, current.NgProduction - previous.NgProduction);
                    }

                    result.Add(new ProductionIncrement(current, okDelta, ngDelta));
                }
            }
        }

        return result;
    }

    /// <summary>按日汇总增量（与 BuildProductionDeltas 的 Day 桶同源）。</summary>
    public static IReadOnlyList<QualityRateSlice> BuildDailySlices(
        DateTime from,
        DateTime to,
        IReadOnlyList<ProductionIncrement> increments,
        int minSample = MinRateSamplePieces)
    {
        var result = new List<QualityRateSlice>();
        for (var day = from.Date; day <= to.Date; day = day.AddDays(1))
        {
            var next = day.AddDays(1);
            var ok = 0;
            var ng = 0;
            foreach (var item in increments)
            {
                if (item.Log.Timestamp >= day && item.Log.Timestamp < next)
                {
                    ok += item.OkDelta;
                    ng += item.NgDelta;
                }
            }
            if (ok + ng > 0)
                result.Add(QualityRateSlice.Create(day.ToString("yyyy-MM-dd"), ok, ng,
                    day: day, minSample: minSample));
        }
        return result;
    }

    /// <summary>按维度汇总增量；minTotal 过滤掉几乎没有样本的边缘组（仍保留全厂总量口径）。</summary>
    public static IReadOnlyList<QualityRateSlice> GroupSlices(
        IReadOnlyList<ProductionIncrement> increments,
        Func<ProductionLog, string> keySelector,
        int minSample = MinRateSamplePieces,
        Func<ProductionLog, string?>? productSelector = null,
        Func<ProductionLog, string?>? recipeSelector = null)
    {
        var groups = new Dictionary<string, (int Ok, int Ng, string? Product, string? Recipe, string? DeviceId, string? Shift)>(
            StringComparer.Ordinal);
        foreach (var item in increments)
        {
            var label = keySelector(item.Log)?.Trim();
            if (string.IsNullOrEmpty(label) || label == "—")
                label = AssistantQualityVocabulary.Unfilled;
            groups.TryGetValue(label, out var acc);
            groups[label] = (
                acc.Ok + item.OkDelta,
                acc.Ng + item.NgDelta,
                productSelector?.Invoke(item.Log) ?? acc.Product,
                recipeSelector?.Invoke(item.Log) ?? acc.Recipe,
                item.Log.DeviceId,
                item.Log.ShiftName);
        }

        return groups
            .Where(g => g.Value.Ok + g.Value.Ng >= minSample)
            .Select(g => new QualityRateSlice(
                g.Key, g.Value.Ok, g.Value.Ng, g.Value.Ok + g.Value.Ng,
                (g.Value.Ok + g.Value.Ng) > 0 ? (double)g.Value.Ng / (g.Value.Ok + g.Value.Ng) : 0,
                WilsonLow(g.Value.Ng, g.Value.Ok + g.Value.Ng),
                WilsonHigh(g.Value.Ng, g.Value.Ok + g.Value.Ng),
                g.Value.Ok + g.Value.Ng < minSample,
                g.Value.Product, g.Value.Recipe, g.Value.DeviceId, g.Value.Shift))
            .OrderByDescending(x => x.DefectRate)
            .ThenByDescending(x => x.Total)
            .ThenBy(x => x.Label, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>缺陷帕累托（A ≤80%、B ≤90%、C 其余），与质量页/复盘页累计占比口径一致。</summary>
    public static IReadOnlyList<QualityDefectRankRow> BuildPareto(
        IReadOnlyDictionary<string, int> counts,
        int maxRows = 10)
    {
        var ordered = counts
            .Where(pair => pair.Value > 0 && !string.IsNullOrWhiteSpace(pair.Key))
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .ToList();
        var total = ordered.Sum(pair => pair.Value);
        if (total <= 0)
            return [];
        var cumulative = 0.0;
        var rows = new List<QualityDefectRankRow>(Math.Min(maxRows, ordered.Count));
        for (var index = 0; index < ordered.Count && index < maxRows; index++)
        {
            var share = ordered[index].Value / (double)total;
            cumulative += share;
            var abc = cumulative <= 0.80
                ? AssistantQualityVocabulary.ParetoAbcA
                : cumulative <= 0.90
                    ? AssistantQualityVocabulary.ParetoAbcB
                    : AssistantQualityVocabulary.ParetoAbcC;
            rows.Add(new QualityDefectRankRow(ordered[index].Key, ordered[index].Value,
                share, cumulative, abc));
        }
        return rows;
    }
}
