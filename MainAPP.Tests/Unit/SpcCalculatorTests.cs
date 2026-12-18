using Kanban.Contracts.Metrics;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>SPC 引擎单元测试：过程能力 Cp/Cpk 与 I-MR 控制图 Nelson 判异。</summary>
public class SpcCalculatorTests
{
    [Fact]
    public void ComputeCapability_KnownSample_CalculatesMeanStdDevAndIndices()
    {
        var result = SpcCalculator.ComputeCapability([9, 10, 11, 10], 7, 13);

        Assert.Equal(4, result.SampleCount);
        Assert.Equal(10, result.Mean, 10);
        Assert.Equal(Math.Sqrt(2.0 / 3.0), result.StdDev, 9);
        Assert.Equal(6.0 / (6 * Math.Sqrt(2.0 / 3.0)), result.Cp!.Value, 9);
        Assert.Equal(3.0 / (3 * Math.Sqrt(2.0 / 3.0)), result.Cpk!.Value, 9);
        Assert.Equal(0, result.OutOfSpecCount);
        Assert.Equal(0, result.EstimatedPpm);
    }

    [Fact]
    public void ComputeCapability_OutOfSpec_CountedAndConvertedToPpm()
    {
        var result = SpcCalculator.ComputeCapability([5, 10, 10, 15], 8, 12);

        Assert.Equal(2, result.OutOfSpecCount);
        Assert.Equal(500_000, result.EstimatedPpm);
        Assert.Equal(0.5, result.OutOfSpecRate, 9);
    }

    [Fact]
    public void ComputeCapability_SingleSidedLimit_OnlyCpkComputed()
    {
        var result = SpcCalculator.ComputeCapability([9, 10, 11, 10], null, 13);

        Assert.Null(result.Cp);
        Assert.Equal(3.0 / (3 * Math.Sqrt(2.0 / 3.0)), result.Cpk!.Value, 9);
        Assert.True(result.HasLimits);
    }

    [Fact]
    public void ComputeCapability_NoLimits_IndicesAreNull()
    {
        var result = SpcCalculator.ComputeCapability([1, 2, 3]);

        Assert.Null(result.Cp);
        Assert.Null(result.Cpk);
        Assert.Equal(0, result.OutOfSpecCount);
    }

    [Fact]
    public void ComputeCapability_ZeroVariance_IndicesAreNull()
    {
        var result = SpcCalculator.ComputeCapability([10, 10, 10], 8, 12);

        Assert.Equal(0, result.StdDev);
        Assert.Null(result.Cp);
        Assert.Null(result.Cpk);
    }

    [Fact]
    public void ComputeCapability_FiltersNonFiniteValues_AndHandlesEmpty()
    {
        var result = SpcCalculator.ComputeCapability([1, double.NaN, 3, double.PositiveInfinity], 0, 10);

        Assert.Equal(2, result.SampleCount);
        Assert.Equal(2, result.Mean, 9);

        var empty = SpcCalculator.ComputeCapability([], 0, 1);
        Assert.Equal(0, empty.SampleCount);
        Assert.Null(empty.Cp);
        Assert.Null(empty.Cpk);
    }

    [Fact]
    public void ComputeCapability_SingleSample_CpkNullBecauseStdDevZero()
    {
        var result = SpcCalculator.ComputeCapability([10], 8, 12);

        Assert.Equal(1, result.SampleCount);
        Assert.Null(result.Cpk);
    }

    [Fact]
    public void ComputeCapability_AsymmetricLimits_UsesMinSideForCpk()
    {
        // 均值偏向规格上限：Cpk 应由上限侧决定
        var result = SpcCalculator.ComputeCapability([10, 11, 12, 13], 0, 14);

        var upperSide = (14 - result.Mean) / (3 * result.StdDev);
        Assert.Equal(upperSide, result.Cpk!.Value, 9);
        Assert.True(result.Cpk < result.Cp);
    }

    [Fact]
    public void BuildControlChart_EmptyAndSingleSample()
    {
        var empty = SpcCalculator.BuildControlChart([]);
        Assert.Equal(0, empty.SampleCount);
        Assert.Empty(empty.Points);
        Assert.False(empty.HasSignal);

        var single = SpcCalculator.BuildControlChart([5]);
        Assert.Equal(1, single.SampleCount);
        Assert.Equal(5, single.CenterLine);
        Assert.Single(single.Points);
        Assert.False(single.HasSignal);
    }

    [Fact]
    public void BuildControlChart_Outlier_FlagsBeyond3Sigma()
    {
        var values = new List<double> { 10, 10, 10, 10, 10, 10, 10, 10, 10, 50 };

        var chart = SpcCalculator.BuildControlChart(values);

        Assert.True(chart.Points[^1].IsOutOfControl);
        Assert.Contains(chart.Violations, v => v.Rule == SpcViolationRule.Beyond3Sigma && v.Index == 9);
    }

    [Fact]
    public void BuildControlChart_SixIncreasing_FlagsTrending()
    {
        var chart = SpcCalculator.BuildControlChart([1, 2, 3, 4, 5, 6]);

        Assert.Contains(chart.Violations, v => v.Rule == SpcViolationRule.SixTrending && v.Index == 5);
    }

    [Fact]
    public void BuildControlChart_NineSameSide_FlagsRunRule()
    {
        // 前 9 点全部高于整体系列均值（尾部 3 个 0 拉低均值），第 9 点（下标 8）触发规则 2
        var values = new List<double> { 10, 10.2, 10.1, 10.2, 10.1, 10.2, 10.1, 10.2, 10.1, 0, 0, 0 };

        var chart = SpcCalculator.BuildControlChart(values);

        Assert.True(chart.CenterLine < 10);
        Assert.Contains(chart.Violations, v => v.Rule == SpcViolationRule.NineSameSide && v.Index == 8);
    }

    [Fact]
    public void BuildControlChart_TwoOfThreeBeyond2Sigma_Signal()
    {
        // 中心附近 6 个点，随后连续 2 个高位点，第 3 个点回到中心 → 触发规则 4
        var values = new List<double> { 10, 10.1, 9.9, 10, 10.1, 9.9, 20, 21, 10.2 };

        var chart = SpcCalculator.BuildControlChart(values);

        Assert.Contains(chart.Violations, v => v.Rule == SpcViolationRule.TwoOfThreeBeyond2Sigma);
    }

    [Fact]
    public void BuildControlChart_ConstantSeries_HasNoViolations()
    {
        var chart = SpcCalculator.BuildControlChart([10, 10, 10, 10, 10]);

        Assert.Equal(10, chart.CenterLine);
        Assert.Equal(10, chart.UpperControlLimit);
        Assert.Equal(10, chart.LowerControlLimit);
        Assert.False(chart.HasSignal);
    }
}
