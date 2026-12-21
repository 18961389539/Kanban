using Kanban.Contracts.Dtos;
using MainAPP.Resources;
using MainAPP.Services;
using OxyPlot;
using OxyPlot.Series;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>质量模块图表构建：每日趋势折线、SPC 单值图与移动极差图。</summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class QualityChartServiceTests
{
    [Fact]
    public void BuildQualityTrendChart_BuildsFourSeriesFromTrend()
    {
        var trend = new List<QualityTrendPointDto>
        {
            new() { Date = new DateTime(2026, 3, 1), Inspections = 5, Passed = 4, Failed = 1, Nonconformances = 2 },
            new() { Date = new DateTime(2026, 3, 2), Inspections = 3, Passed = 3, Failed = 0, Nonconformances = 0 },
        };

        var model = ChartService.BuildQualityTrendChart(trend);

        var series = model.Series.OfType<LineSeries>().ToList();
        Assert.Equal(4, series.Count);
        Assert.Equal(Strings.Qm_TrendInspections, series[0].Title);
        Assert.Equal(Strings.Qm_TrendPassed, series[1].Title);
        Assert.Equal(Strings.Qm_TrendFailed, series[2].Title);
        Assert.Equal(Strings.Qm_TrendNcr, series[3].Title);
        Assert.All(series, s => Assert.Equal(2, s.Points.Count));
        Assert.Equal(5, series[0].Points[0].Y);
        Assert.Equal(2, series[3].Points[0].Y);
    }

    [Fact]
    public void BuildQualityTrendChart_EmptyTrend_ReturnsAxesOnly()
    {
        var model = ChartService.BuildQualityTrendChart([]);

        Assert.Empty(model.Series);
        Assert.Equal(2, model.Axes.Count);
    }

    private static QualitySpcChartResponse ChartData() => new()
    {
        DeviceId = "dev-1",
        DeviceName = "装配线1号",
        ItemName = "外径",
        Unit = "mm",
        LowerLimit = 9.8,
        UpperLimit = 10.2,
        SampleCount = 4,
        CenterLine = 10.0,
        UpperControlLimit = 10.3,
        LowerControlLimit = 9.7,
        MovingRangeAverage = 0.1,
        MovingRangeUpperControlLimit = 0.33,
        Values = [10.0, 10.2, 9.9, 10.05],
        Points =
        [
            new QualitySpcPointDto { Index = 0, Value = 10.0 },
            new QualitySpcPointDto { Index = 1, Value = 10.2, IsOutOfControl = true },
            new QualitySpcPointDto { Index = 2, Value = 9.9 },
            new QualitySpcPointDto { Index = 3, Value = 10.05 },
        ],
    };

    [Fact]
    public void BuildSpcIndividualsChart_IncludesSeriesLimitsAndOutlierMarker()
    {
        var model = ChartService.BuildSpcIndividualsChart(ChartData());

        Assert.StartsWith(Strings.Qm_SpcIChart, model.Title);
        Assert.Contains("外径", model.Title);
        var valueSeries = Assert.Single(model.Series.OfType<LineSeries>().Where(s => s.Title == Strings.Qm_SpcValue));
        Assert.Equal(4, valueSeries.Points.Count);
        Assert.Equal(1, valueSeries.Points[0].X);
        Assert.Equal(10.2, valueSeries.Points[1].Y);

        var scatter = Assert.Single(model.Series.OfType<ScatterSeries>());
        Assert.Equal(Strings.Qm_SpcOutOfControl, scatter.Title);
        Assert.Single(scatter.Points);
        Assert.Equal(2, scatter.Points[0].X);

        // 中心线 + UCL/LCL + USL/LSL（4 条水平参考线）
        var lines = model.Series.OfType<LineSeries>().Where(s => s != valueSeries).ToList();
        Assert.Contains(lines, l => l.Title.StartsWith(Strings.Qm_SpcCenterLine));
        Assert.Contains(lines, l => l.Title.StartsWith(Strings.Qm_SpcUpperControlLimit));
        Assert.Contains(lines, l => l.Title.StartsWith(Strings.Qm_SpcLowerControlLimit));
        Assert.Contains(lines, l => l.Title.StartsWith(Strings.Qm_UpperShort));
        Assert.Contains(lines, l => l.Title.StartsWith(Strings.Qm_LowerShort));
    }

    [Fact]
    public void BuildSpcIndividualsChart_NoPoints_ReturnsEmptyModel()
    {
        var model = ChartService.BuildSpcIndividualsChart(new QualitySpcChartResponse());

        Assert.Empty(model.Series);
        Assert.Equal(2, model.Axes.Count);
    }

    [Fact]
    public void BuildSpcMovingRangeChart_ComputesMovingRangesAndOutlier()
    {
        var data = ChartData() with
        {
            Values = [10.0, 10.1, 10.05, 10.6],
            MovingRangeUpperControlLimit = 0.2,
        };

        var model = ChartService.BuildSpcMovingRangeChart(data);

        Assert.StartsWith(Strings.Qm_SpcMrChart, model.Title);
        var mrSeries = Assert.Single(model.Series.OfType<LineSeries>().Where(s => s.Title == Strings.Qm_SpcMovingRange));
        Assert.Equal(3, mrSeries.Points.Count);
        Assert.Equal(0.1, mrSeries.Points[0].Y, 6);
        Assert.Equal(0.55, mrSeries.Points[2].Y, 6);

        // 第三个移动极差 0.55 > UCL 0.2 → 标红
        var scatter = Assert.Single(model.Series.OfType<ScatterSeries>());
        Assert.Single(scatter.Points);
        Assert.Equal(4, scatter.Points[0].X);

        var lines = model.Series.OfType<LineSeries>().Where(s => s != mrSeries).ToList();
        Assert.Contains(lines, l => l.Title.StartsWith(Strings.Qm_SpcMovingRange));
        Assert.Contains(lines, l => l.Title.StartsWith(Strings.Qm_SpcMrUpperLimit));
    }

    [Fact]
    public void BuildSpcMovingRangeChart_SingleValue_ReturnsEmptyModel()
    {
        var model = ChartService.BuildSpcMovingRangeChart(new QualitySpcChartResponse { Values = [10.0] });

        Assert.Empty(model.Series);
    }
}
