namespace Kanban.Contracts.Metrics;

/// <summary>SPC 判异规则（Nelson rules 常用 4 条）。</summary>
public enum SpcViolationRule
{
    /// <summary>规则 1：单点超出 3σ 控制限。</summary>
    Beyond3Sigma = 1,

    /// <summary>规则 2：连续 9 点落在中心线同一侧。</summary>
    NineSameSide = 2,

    /// <summary>规则 3：连续 6 点持续上升或持续下降。</summary>
    SixTrending = 3,

    /// <summary>规则 4：连续 3 点中有 2 点超出同侧 2σ 警戒线。</summary>
    TwoOfThreeBeyond2Sigma = 4,
}

/// <summary>过程能力计算结果（Cp/Cpk 使用整体样本标准差 σ = s(n-1)）。</summary>
public sealed record SpcCapabilityResult
{
    public int SampleCount { get; init; }
    public double Mean { get; init; }
    public double StdDev { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public double? LowerLimit { get; init; }
    public double? UpperLimit { get; init; }

    /// <summary>过程能力指数 Cp = (USL - LSL) / (6σ)；缺任一规格限或 σ=0、样本&lt;2 时为 null。</summary>
    public double? Cp { get; init; }

    /// <summary>过程能力指数 Cpk = min((USL-μ)/3σ, (μ-LSL)/3σ)；只有单侧规格限时取该侧。</summary>
    public double? Cpk { get; init; }

    public int OutOfSpecCount { get; init; }

    /// <summary>超差比例（窗口内实测值超限个数 / 样本数）。</summary>
    public double OutOfSpecRate => SampleCount > 0 ? (double)OutOfSpecCount / SampleCount : 0;

    /// <summary>按实测超差比例折算的 PPM（不依赖正态分布假设）。</summary>
    public int EstimatedPpm => (int)Math.Round(OutOfSpecRate * 1_000_000);

    public bool HasLimits => LowerLimit.HasValue || UpperLimit.HasValue;
}

/// <summary>单值控制图（I 图）上的一个点。</summary>
public sealed record SpcControlPoint(int Index, double Value, bool IsOutOfControl);

/// <summary>判异命中记录（Rule + 触发点下标，下标从 0 开始）。</summary>
public sealed record SpcViolation(SpcViolationRule Rule, int Index);

/// <summary>单值-移动极差（I-MR）控制图结果。</summary>
public sealed record SpcControlChartResult
{
    public int SampleCount { get; init; }
    public double CenterLine { get; init; }
    public double UpperControlLimit { get; init; }
    public double LowerControlLimit { get; init; }
    public double MovingRangeAverage { get; init; }
    public double MovingRangeUpperControlLimit { get; init; }
    public IReadOnlyList<SpcControlPoint> Points { get; init; } = [];
    public IReadOnlyList<SpcViolation> Violations { get; init; } = [];
    public bool HasSignal => Violations.Count > 0;
}

/// <summary>
/// SPC（统计过程控制）纯计算引擎：过程能力 Cp/Cpk 与 I-MR 控制图（Nelson 判异）。
/// 无状态、无 IO，供 Collector 概览统计与前后端页面共用；非有限值（NaN/Infinity）先剔除。
/// 说明：v1 未建模子组（n&gt;1 的子组均值-极差图），Cp/Cpk 与 Ppk 使用同一整体标准差 σ=s(n-1)，
/// 因此 Cp/Cpk 为「基于全部测量值」的过程能力指标（偏保守），对单件测量型检验单口径一致。
/// </summary>
public static class SpcCalculator
{
    /// <summary>d2 常数（n=2 移动极差）：σ 估计 = MR-bar / 1.128。</summary>
    public const double D2ForTwo = 1.128;

    /// <summary>3σ 控制限系数：3 / d2(2) = 2.659…。</summary>
    public const double IndividualsLimitFactor = 3.0 / D2ForTwo;

    /// <summary>移动极差上控制限系数 D4（n=2）：3.267。</summary>
    public const double MovingRangeLimitFactor = 3.267;

    /// <summary>计算过程能力（Cp/Cpk、均值、样本标准差、超差数）。</summary>
    public static SpcCapabilityResult ComputeCapability(
        IReadOnlyList<double> values,
        double? lowerLimit = null,
        double? upperLimit = null)
    {
        var data = Clean(values);
        if (data.Count == 0)
            return new SpcCapabilityResult { LowerLimit = lowerLimit, UpperLimit = upperLimit };

        var mean = data.Average();
        var std = SampleStdDev(data, mean);
        var hasLower = lowerLimit.HasValue;
        var hasUpper = upperLimit.HasValue;
        var outOfSpec = 0;
        if (hasLower || hasUpper)
        {
            foreach (var value in data)
            {
                if ((hasLower && value < lowerLimit!.Value) || (hasUpper && value > upperLimit!.Value))
                    outOfSpec++;
            }
        }

        double? cp = null;
        double? cpk = null;
        if (std > 0 && (hasLower || hasUpper))
        {
            if (hasLower && hasUpper && upperLimit!.Value > lowerLimit!.Value)
                cp = (upperLimit.Value - lowerLimit.Value) / (6 * std);

            double? upperIndex = hasUpper ? (upperLimit!.Value - mean) / (3 * std) : null;
            double? lowerIndex = hasLower ? (mean - lowerLimit!.Value) / (3 * std) : null;
            cpk = upperIndex.HasValue && lowerIndex.HasValue
                ? Math.Min(upperIndex.Value, lowerIndex.Value)
                : upperIndex ?? lowerIndex;
        }

        return new SpcCapabilityResult
        {
            SampleCount = data.Count,
            Mean = mean,
            StdDev = std,
            Min = data.Min(),
            Max = data.Max(),
            LowerLimit = lowerLimit,
            UpperLimit = upperLimit,
            Cp = cp,
            Cpk = cpk,
            OutOfSpecCount = outOfSpec,
        };
    }

    /// <summary>构建 I-MR 单值控制图并标记 Nelson 判异点。</summary>
    public static SpcControlChartResult BuildControlChart(IReadOnlyList<double> values)
    {
        var data = Clean(values);
        if (data.Count == 0)
            return new SpcControlChartResult();

        var mean = data.Average();
        if (data.Count == 1)
        {
            return new SpcControlChartResult
            {
                SampleCount = 1,
                CenterLine = mean,
                Points = [new SpcControlPoint(0, data[0], false)],
            };
        }

        var movingRangeSum = 0.0;
        for (var i = 1; i < data.Count; i++)
            movingRangeSum += Math.Abs(data[i] - data[i - 1]);
        var mrBar = movingRangeSum / (data.Count - 1);

        var upper = mean + IndividualsLimitFactor * mrBar;
        var lower = mean - IndividualsLimitFactor * mrBar;
        var mrUpper = MovingRangeLimitFactor * mrBar;
        var sigma = mrBar / D2ForTwo;

        var points = new List<SpcControlPoint>(data.Count);
        for (var i = 0; i < data.Count; i++)
        {
            var value = data[i];
            points.Add(new SpcControlPoint(i, value, value > upper || value < lower));
        }

        var violations = new List<SpcViolation>();
        var seen = new HashSet<(SpcViolationRule Rule, int Index)>();

        void Add(SpcViolationRule rule, int index)
        {
            if (seen.Add((rule, index)))
                violations.Add(new SpcViolation(rule, index));
        }

        // 规则 1：单点超出 3σ 控制限。
        for (var i = 0; i < points.Count; i++)
        {
            if (points[i].IsOutOfControl)
                Add(SpcViolationRule.Beyond3Sigma, i);
        }

        // 规则 2：连续 9 点落在中心线同一侧（等于中心线不计入任何一侧，会中断连续）。
        for (var end = 8; end < data.Count; end++)
        {
            var start = end - 8;
            var allAbove = true;
            var allBelow = true;
            for (var i = start; i <= end; i++)
            {
                if (data[i] <= mean) allAbove = false;
                if (data[i] >= mean) allBelow = false;
            }
            if (allAbove || allBelow)
                Add(SpcViolationRule.NineSameSide, end);
        }

        // 规则 3：连续 6 点严格递增或严格递减。
        for (var end = 5; end < data.Count; end++)
        {
            var start = end - 5;
            var increasing = true;
            var decreasing = true;
            for (var i = start + 1; i <= end; i++)
            {
                if (data[i] <= data[i - 1]) increasing = false;
                if (data[i] >= data[i - 1]) decreasing = false;
            }
            if (increasing || decreasing)
                Add(SpcViolationRule.SixTrending, end);
        }

        // 规则 4：连续 3 点中有 2 点超出同侧 2σ 警戒线。
        if (sigma > 0)
        {
            var twoSigma = 2 * sigma;
            for (var end = 2; end < data.Count; end++)
            {
                var above = 0;
                var below = 0;
                for (var i = end - 2; i <= end; i++)
                {
                    if (data[i] > mean + twoSigma) above++;
                    if (data[i] < mean - twoSigma) below++;
                }
                if (above >= 2 || below >= 2)
                    Add(SpcViolationRule.TwoOfThreeBeyond2Sigma, end);
            }
        }

        return new SpcControlChartResult
        {
            SampleCount = data.Count,
            CenterLine = mean,
            UpperControlLimit = upper,
            LowerControlLimit = lower,
            MovingRangeAverage = mrBar,
            MovingRangeUpperControlLimit = mrUpper,
            Points = points,
            Violations = violations,
        };
    }

    /// <summary>剔除 NaN / Infinity，保留原始顺序。</summary>
    private static List<double> Clean(IReadOnlyList<double> values)
    {
        var result = new List<double>(values.Count);
        foreach (var value in values)
        {
            if (double.IsFinite(value))
                result.Add(value);
        }
        return result;
    }

    /// <summary>样本标准差（n-1）；样本不足 2 个返回 0。</summary>
    private static double SampleStdDev(List<double> data, double mean)
    {
        if (data.Count < 2) return 0;
        var sumSquares = 0.0;
        foreach (var value in data)
        {
            var diff = value - mean;
            sumSquares += diff * diff;
        }
        return Math.Sqrt(sumSquares / (data.Count - 1));
    }
}
