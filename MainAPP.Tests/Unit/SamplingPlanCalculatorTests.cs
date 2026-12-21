using Kanban.Contracts.Metrics;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>抽样方案参考计算器（GB/T 2828.1 一般检验水平 II 样本量 + 二项 AQL 接收数）。</summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class SamplingPlanCalculatorTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(8, 2)]
    [InlineData(15, 3)]
    [InlineData(25, 5)]
    [InlineData(50, 8)]
    [InlineData(90, 13)]
    [InlineData(150, 20)]
    [InlineData(280, 32)]
    [InlineData(500, 50)]
    [InlineData(1200, 80)]
    [InlineData(3200, 125)]
    [InlineData(10000, 200)]
    [InlineData(35000, 315)]
    [InlineData(150000, 500)]
    [InlineData(500000, 800)]
    [InlineData(500001, 1250)]
    public void ResolveSampleSize_FollowsGeneralInspectionLevelII(int lotSize, int expected)
        => Assert.Equal(expected, SamplingPlanCalculator.ResolveSampleSize(lotSize));

    [Fact]
    public void Calculate_Lot500_Aql2_5_ReturnsSample50_Ac3_Re4()
    {
        var plan = SamplingPlanCalculator.Calculate(500, 2.5);

        Assert.Equal(500, plan.LotSize);
        Assert.Equal(2.5, plan.AqlPercent);
        Assert.Equal(50, plan.SampleSize);
        Assert.Equal(3, plan.AcceptanceNumber);
        Assert.Equal(4, plan.RejectionNumber);
    }

    [Fact]
    public void Calculate_Lot100_Aql1_0_ReturnsSample20_Ac0_Re1()
    {
        // n=20, p=0.01: P(X=0)=0.99^20≈0.818 < 0.95；P(X≤1)≈0.983 ≥ 0.95 ⇒ Ac=1
        var plan = SamplingPlanCalculator.Calculate(100, 1.0);

        Assert.Equal(20, plan.SampleSize);
        Assert.Equal(1, plan.AcceptanceNumber);
        Assert.Equal(2, plan.RejectionNumber);
    }

    [Fact]
    public void ResolveAcceptanceNumber_SmallSample_UsesBinomialCumulative()
    {
        // n=5, p=0.04: P(X=0)=0.96^5≈0.815 < 0.95；P(X≤1)≈0.985 ≥ 0.95 ⇒ Ac=1
        Assert.Equal(1, SamplingPlanCalculator.ResolveAcceptanceNumber(5, 0.04));
        Assert.Equal(0, SamplingPlanCalculator.ResolveAcceptanceNumber(0, 0.04));
        Assert.Equal(0, SamplingPlanCalculator.ResolveAcceptanceNumber(10, 0));
        Assert.Equal(10, SamplingPlanCalculator.ResolveAcceptanceNumber(10, 1));
    }

    [Theory]
    [InlineData(0, 2.5)]
    [InlineData(-5, 2.5)]
    [InlineData(100, 0)]
    [InlineData(100, -1)]
    [InlineData(100, 100)]
    [InlineData(100, double.NaN)]
    public void Calculate_InvalidArguments_Throw(int lotSize, double aql)
        => Assert.Throws<ArgumentOutOfRangeException>(() => SamplingPlanCalculator.Calculate(lotSize, aql));
}
