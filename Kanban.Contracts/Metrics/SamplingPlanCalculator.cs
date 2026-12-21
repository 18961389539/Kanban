namespace Kanban.Contracts.Metrics;

/// <summary>抽样方案计算结果（计数型一次抽样）。</summary>
public sealed record SamplingPlanResult
{
    public int LotSize { get; init; }
    public double AqlPercent { get; init; }
    public int SampleSize { get; init; }
    public int AcceptanceNumber { get; init; }
    public int RejectionNumber => AcceptanceNumber + 1;
}

/// <summary>
/// 计数型抽样方案参考计算器（GB/T 2828.1 一般检验水平 II 的样本量代码 + AQL 接收限）：
/// - 样本量 n 按批量区间取一般检验水平 II 的样本量代码（字码 A~Q 对应固定样本量）；
/// - 接收数 Ac 取满足「二项分布下 P(X ≤ Ac | n, p=AQL) ≥ 95%」的最小整数，拒收数 Re = Ac + 1；
/// 该近似在常用 AQL（0.65/1.0/1.5/2.5/4.0）与代码区间内与标准表一致，用于内部抽样参考，
/// 正式合同/体系审核场景仍应以标准原表或客户约定为准。
/// </summary>
public static class SamplingPlanCalculator
{
    /// <summary>接收概率目标（由 AQL 定义：批质量等于 AQL 时以高概率接收）。</summary>
    public const double AcceptanceProbability = 0.95;

    /// <summary>按批量与 AQL（百分比，如 2.5）计算一次抽样方案。</summary>
    public static SamplingPlanResult Calculate(int lotSize, double aqlPercent)
    {
        if (lotSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(lotSize), "Lot size must be positive.");
        if (!double.IsFinite(aqlPercent) || aqlPercent <= 0 || aqlPercent >= 100)
            throw new ArgumentOutOfRangeException(nameof(aqlPercent), "AQL must be between 0 and 100 (percent).");

        var sampleSize = ResolveSampleSize(lotSize);
        var acceptance = ResolveAcceptanceNumber(sampleSize, aqlPercent / 100.0);
        return new SamplingPlanResult
        {
            LotSize = lotSize,
            AqlPercent = aqlPercent,
            SampleSize = sampleSize,
            AcceptanceNumber = acceptance,
        };
    }

    /// <summary>GB/T 2828.1 一般检验水平 II 样本量代码对应的样本量（批量区间→n）。</summary>
    public static int ResolveSampleSize(int lotSize) => lotSize switch
    {
        <= 1 => lotSize,
        <= 8 => 2,
        <= 15 => 3,
        <= 25 => 5,
        <= 50 => 8,
        <= 90 => 13,
        <= 150 => 20,
        <= 280 => 32,
        <= 500 => 50,
        <= 1200 => 80,
        <= 3200 => 125,
        <= 10000 => 200,
        <= 35000 => 315,
        <= 150000 => 500,
        <= 500000 => 800,
        _ => 1250,
    };

    /// <summary>接收数 Ac：满足二项分布累计概率 ≥ 95% 的最小 k（k ∈ [0, n]）。</summary>
    public static int ResolveAcceptanceNumber(int sampleSize, double aqlFraction)
    {
        if (sampleSize <= 0)
            return 0;
        if (aqlFraction <= 0)
            return 0;
        if (aqlFraction >= 1)
            return sampleSize;

        // 递推计算二项分布概率：P(X=0)=(1-p)^n，P(X=k)=P(X=k-1)*(n-k+1)/k*p/(1-p)。
        var p = aqlFraction;
        var q = 1.0 - p;
        var term = Math.Exp(sampleSize * Math.Log(q));
        var cumulative = term;
        if (cumulative >= AcceptanceProbability)
            return 0;

        var ratio = p / q;
        for (var k = 1; k <= sampleSize; k++)
        {
            term *= (sampleSize - k + 1) / (double)k * ratio;
            cumulative += term;
            if (cumulative >= AcceptanceProbability)
                return k;
        }
        return sampleSize;
    }
}
