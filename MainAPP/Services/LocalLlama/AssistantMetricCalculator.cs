using System.Globalization;

namespace MainAPP.Services;

/// <summary>
/// 所有派生指标的唯一计算入口。大模型只负责理解意图、选择工具和解释结果；
/// 环比、同比、百分比变化、OEE 损失、产能损失、平均故障时间、排名、趋势、班次对比一律由这里计算，
/// 并把结果作为带来源的证据写回 <see cref="AssistantEvidenceStore"/>，供回答校验与来源追溯。
/// </summary>
public sealed class AssistantMetricCalculator
{
    private readonly AssistantEvidenceStore _store;
    private readonly DateTime _collectedAt;

    public AssistantMetricCalculator(AssistantEvidenceStore store, DateTime? collectedAt = null)
    {
        _store = store;
        _collectedAt = collectedAt ?? DateTime.Now;
    }

    private string CalcSource(string formula, params string[] inputs)
        => "calc:" + formula + "(" + string.Join(",", inputs) + ")";

    private AssistantEvidence Emit(
        string deviceId,
        string metric,
        decimal value,
        string unit,
        DateTime from,
        DateTime to,
        string source)
        => _store.Add(new AssistantEvidence(
            "", deviceId, metric, Round(value, unit), unit, from, to, source, _collectedAt));

    private static decimal Round(decimal value, string unit)
        => decimal.Round(value, unit == AssistantUnit.Piece || unit == AssistantUnit.Count || unit == AssistantUnit.Rank ? 0 : 1,
            MidpointRounding.AwayFromZero);

    /// <summary>环比：本期相对上期的差值与百分比变化。返回一个或两个派生证据。</summary>
    public IReadOnlyList<AssistantEvidence> PeriodOverPeriod(AssistantEvidence current, AssistantEvidence previous)
    {
        var inputs = new[] { current.EvidenceId, previous.EvidenceId };
        var result = new List<AssistantEvidence>();
        var delta = current.Value - previous.Value;
        var isRate = current.Unit == AssistantUnit.Percent;
        result.Add(Emit(current.DeviceId, isRate ? AssistantMetric.PercentagePointChange : AssistantMetric.PeriodOverPeriod,
            delta, isRate ? AssistantUnit.PercentagePoint : current.Unit,
            current.From, current.To, CalcSource("period_over_period", inputs)));
        if (previous.Value != 0)
            result.Add(Emit(current.DeviceId, AssistantMetric.PercentChange,
                delta / Math.Abs(previous.Value) * 100m, AssistantUnit.Percent,
                current.From, current.To, CalcSource("period_over_period_pct", inputs)));
        return result;
    }

    /// <summary>同比：本期相对去年同期。</summary>
    public IReadOnlyList<AssistantEvidence> YearOverYear(AssistantEvidence current, AssistantEvidence lastYear)
        => PercentChange(current, lastYear, AssistantMetric.YearOverYear);

    /// <summary>百分比变化 = (当前 - 基准) / |基准| × 100%。</summary>
    public IReadOnlyList<AssistantEvidence> PercentChange(
        AssistantEvidence current, AssistantEvidence baseline, string metric = AssistantMetric.PercentChange)
    {
        if (baseline.Value == 0)
            return [];
        var pct = (current.Value - baseline.Value) / Math.Abs(baseline.Value) * 100m;
        return [Emit(current.DeviceId, metric, pct, AssistantUnit.Percent,
            current.From, current.To, CalcSource("percent_change", current.EvidenceId, baseline.EvidenceId))];
    }

    /// <summary>百分点变化：两个百分比指标之差。</summary>
    public AssistantEvidence PercentagePointChange(AssistantEvidence current, AssistantEvidence baseline)
        => Emit(current.DeviceId, AssistantMetric.PercentagePointChange,
            current.Value - baseline.Value, AssistantUnit.PercentagePoint,
            current.From, current.To, CalcSource("percentage_point_change", current.EvidenceId, baseline.EvidenceId));

    /// <summary>
    /// OEE 损失（百分点）：按 良品率 × 性能率 × 开动率 分解，分别给出良品、性能、开动三方损失与总损失。
    /// 输入为显示口径的百分比（如 72.3 表示 72.3%）。
    /// </summary>
    public IReadOnlyList<AssistantEvidence> OeeLoss(
        AssistantEvidence quality, AssistantEvidence performance, AssistantEvidence availability,
        DateTime from, DateTime to)
    {
        var q = ClampPercent(quality.Value) / 100m;
        var p = ClampPercent(performance.Value) / 100m;
        var a = ClampPercent(availability.Value) / 100m;
        var oee = q * p * a;
        var device = quality.DeviceId;
        var inputs = new[] { quality.EvidenceId, performance.EvidenceId, availability.EvidenceId };
        return
        [
            Emit(device, AssistantMetric.OeeLoss, (1m - oee) * 100m, AssistantUnit.PercentagePoint,
                from, to, CalcSource("oee_loss_total", inputs)),
            Emit(device, AssistantMetric.OeeLoss, (1m - q) * p * a * 100m, AssistantUnit.PercentagePoint,
                from, to, CalcSource("oee_loss_quality", inputs)),
            Emit(device, AssistantMetric.OeeLoss, q * (1m - p) * a * 100m, AssistantUnit.PercentagePoint,
                from, to, CalcSource("oee_loss_performance", inputs)),
            Emit(device, AssistantMetric.OeeLoss, q * p * (1m - a) * 100m, AssistantUnit.PercentagePoint,
                from, to, CalcSource("oee_loss_availability", inputs)),
        ];
    }

    /// <summary>产能损失 = 理想产量（目标产能 × 运行小时） - 实际产量。</summary>
    public AssistantEvidence? CapacityLoss(
        string deviceId, decimal targetPerHour, decimal runHours, AssistantEvidence actualOutput,
        DateTime from, DateTime to)
    {
        if (targetPerHour <= 0 || runHours <= 0)
            return null;
        var ideal = targetPerHour * runHours;
        var loss = Math.Max(0m, ideal - actualOutput.Value);
        return Emit(deviceId, AssistantMetric.CapacityLoss, loss, AssistantUnit.Piece,
            from, to, CalcSource("capacity_loss", actualOutput.EvidenceId));
    }

    /// <summary>平均故障时间 MTBF = 运行总小时 / 故障次数。</summary>
    public AssistantEvidence? Mtbf(string deviceId, decimal runHours, int failureCount, DateTime from, DateTime to)
        => failureCount <= 0 ? null
            : Emit(deviceId, AssistantMetric.Mtbf, runHours / failureCount, AssistantUnit.Hour,
                from, to, CalcSource("mtbf"));

    /// <summary>平均修复时间 MTTR = 报警总分钟 / 报警次数。</summary>
    public AssistantEvidence? Mttr(string deviceId, decimal alarmMinutes, int alarmCount, DateTime from, DateTime to)
        => alarmCount <= 0 ? null
            : Emit(deviceId, AssistantMetric.Mttr, alarmMinutes / alarmCount, AssistantUnit.Minute,
                from, to, CalcSource("mttr"));

    /// <summary>排名：按指标值降序（或升序）给每台设备计算名次，名次从 1 开始，并列同名。</summary>
    public IReadOnlyList<AssistantEvidence> Rank(
        IReadOnlyList<AssistantEvidence> values, bool descending = true, string? metric = null)
    {
        var ordered = (descending
                ? values.OrderByDescending(item => item.Value)
                : values.OrderBy(item => item.Value))
            .ThenBy(item => item.DeviceId, StringComparer.Ordinal)
            .ToList();
        var result = new List<AssistantEvidence>();
        var rank = 0;
        decimal? previous = null;
        for (var i = 0; i < ordered.Count; i++)
        {
            if (previous == null || ordered[i].Value != previous.Value)
                rank = i + 1;
            previous = ordered[i].Value;
            result.Add(Emit(ordered[i].DeviceId, metric ?? AssistantMetric.Rank, rank, AssistantUnit.Rank,
                ordered[i].From, ordered[i].To, CalcSource("rank", ordered[i].EvidenceId)));
        }

        return result;
    }

    /// <summary>趋势变化：按时间顺序取首末差值，并给出每单位时间斜率（放在 Source 里）。</summary>
    public AssistantEvidence? Trend(IReadOnlyList<AssistantEvidence> orderedSeries)
    {
        if (orderedSeries.Count < 2)
            return null;
        var sorted = orderedSeries.OrderBy(item => item.From).ToList();
        var first = sorted[0];
        var last = sorted[^1];
        var delta = last.Value - first.Value;
        var hours = (last.To - first.From).TotalHours;
        var slope = hours > 0 ? delta / (decimal)hours : 0m;
        return Emit(last.DeviceId, AssistantMetric.Trend, delta, last.Unit,
            first.From, last.To,
            CalcSource("trend", first.EvidenceId, last.EvidenceId)
            + ";slope=" + slope.ToString("0.####", CultureInfo.InvariantCulture));
    }

    /// <summary>班次对比：给出两个班次同指标的差值与百分比变化。</summary>
    public IReadOnlyList<AssistantEvidence> ShiftComparison(AssistantEvidence shiftA, AssistantEvidence shiftB)
    {
        var isRate = shiftA.Unit == AssistantUnit.Percent;
        var delta = shiftA.Value - shiftB.Value;
        var result = new List<AssistantEvidence>
        {
            Emit(shiftA.DeviceId, AssistantMetric.ShiftComparison, delta,
                isRate ? AssistantUnit.PercentagePoint : shiftA.Unit,
                shiftA.From, shiftA.To, CalcSource("shift_comparison", shiftA.EvidenceId, shiftB.EvidenceId)),
        };
        if (shiftB.Value != 0)
            result.Add(Emit(shiftA.DeviceId, AssistantMetric.PercentChange,
                delta / Math.Abs(shiftB.Value) * 100m, AssistantUnit.Percent,
                shiftA.From, shiftA.To, CalcSource("shift_comparison_pct", shiftA.EvidenceId, shiftB.EvidenceId)));
        return result;
    }

    private static decimal ClampPercent(decimal value) => Math.Max(0m, Math.Min(100m, value));
}
