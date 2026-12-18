using System.Linq;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>
/// 质量仿真数据生成器测试：可复现性（固定种子）、30 天分布（类型/状态混合）、
/// 超差派生 NCR 字段完整性、历史时间戳窗口约束。
/// </summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public class SampleDataSeederTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 1, 10, 30, 0);

    private static List<(string Id, string Name)> Devices(int count = 5)
        => Enumerable.Range(1, count).Select(i => ($"dev-{i}", $"装配线{i}号")).ToList();

    [Fact]
    public void BuildSampleQualityData_IsDeterministic_ForSameInputs()
    {
        var devices = Devices();
        var a = SampleDataSeeder.BuildSampleQualityData(devices, FixedNow);
        var b = SampleDataSeeder.BuildSampleQualityData(devices, FixedNow);

        Assert.Equal(a.InspectionCount, b.InspectionCount);
        Assert.Equal(a.NcrCount, b.NcrCount);

        for (var i = 0; i < a.Inspections.Count; i++)
        {
            var x = a.Inspections[i].Inspection;
            var y = b.Inspections[i].Inspection;
            Assert.Equal(x.CreatedAt, y.CreatedAt);
            Assert.Equal(x.Type, y.Type);
            Assert.Equal(x.DeviceId, y.DeviceId);
            Assert.Equal(x.Status, y.Status);
            Assert.Equal(x.Items.Count, y.Items.Count);
            for (var j = 0; j < x.Items.Count; j++)
            {
                Assert.Equal(x.Items[j].ItemName, y.Items[j].ItemName);
                Assert.Equal(x.Items[j].Measurements, y.Items[j].Measurements);
            }
        }
    }

    [Fact]
    public void BuildSampleQualityData_SpansWindow_WithMixedTypesStatusesAndMultipleDevices()
    {
        var devices = Devices();
        var data = SampleDataSeeder.BuildSampleQualityData(devices, FixedNow);

        Assert.True(data.InspectionCount >= 50, $"inspections={data.InspectionCount}");

        var types = data.Inspections.Select(x => x.Inspection.Type).Distinct().ToList();
        Assert.Contains(QualityInspectionType.IQC, types);
        Assert.Contains(QualityInspectionType.IPQC, types);
        Assert.Contains(QualityInspectionType.FQC, types);
        Assert.Contains(QualityInspectionType.OQC, types);
        Assert.Contains(QualityInspectionType.FirstArticle, types);

        var statuses = data.Inspections.Select(x => x.Inspection.Status).Distinct().ToList();
        Assert.Contains(QualityInspectionStatus.Closed, statuses);
        Assert.Contains(QualityInspectionStatus.Open, statuses);

        var deviceIds = data.Inspections.Select(x => x.Inspection.DeviceId).Distinct().ToList();
        Assert.True(deviceIds.Count >= 2, "应覆盖多台设备");

        // 时间戳落在 [now-30d, now] 窗口内
        var min = FixedNow.AddDays(-SampleDataSeeder.DefaultDays);
        foreach (var bundle in data.Inspections)
        {
            Assert.InRange(bundle.Inspection.CreatedAt, min, FixedNow);
            Assert.All(bundle.Inspection.Items, it => Assert.True(it.Measurements.Count >= 3));
            Assert.All(bundle.Inspection.Items, it =>
                Assert.NotEqual(QualityInspectionResult.Pending, it.Result));
        }
    }

    [Fact]
    public void BuildSampleQualityData_FailedInspectionsDeriveNcrs_WithPopulatedFields()
    {
        var devices = Devices();
        var data = SampleDataSeeder.BuildSampleQualityData(devices, FixedNow);

        // 异常期保证存在超差检验单，且每条超差单至少派生 1 条 NCR
        Assert.True(data.FailedInspectionCount > 0, "应存在不合格检验单");
        foreach (var bundle in data.Inspections.Where(x => x.Inspection.Result == QualityInspectionResult.Fail))
        {
            Assert.NotEmpty(bundle.Ncrs);
            foreach (var ncr in bundle.Ncrs)
            {
                Assert.False(string.IsNullOrWhiteSpace(ncr.DefectName));
                Assert.False(string.IsNullOrWhiteSpace(ncr.ItemName));
                Assert.False(string.IsNullOrWhiteSpace(ncr.Owner));
                Assert.False(string.IsNullOrWhiteSpace(ncr.RootCause));
                Assert.False(string.IsNullOrWhiteSpace(ncr.Action));
                Assert.True(ncr.Qty >= 1);
                Assert.InRange(ncr.CreatedAt, bundle.Inspection.CreatedAt, FixedNow);
                if (ncr.Status == NonconformanceStatus.Closed)
                    Assert.NotNull(ncr.ClosedAt);
            }
        }

        // 合格单不应派生 NCR
        foreach (var bundle in data.Inspections.Where(x => x.Inspection.Result == QualityInspectionResult.Pass))
            Assert.Empty(bundle.Ncrs);
    }

    [Fact]
    public void BuildSampleQualityData_ClosedRecordsCarryClosedAtWithinWindow()
    {
        var devices = Devices(3);
        var data = SampleDataSeeder.BuildSampleQualityData(devices, FixedNow);

        foreach (var bundle in data.Inspections.Where(x => x.Inspection.Status == QualityInspectionStatus.Closed))
        {
            Assert.NotNull(bundle.Inspection.ClosedAt);
            Assert.InRange(bundle.Inspection.ClosedAt!.Value, bundle.Inspection.CreatedAt, FixedNow);
        }

        foreach (var ncr in data.StandaloneNcrs)
        {
            Assert.InRange(ncr.CreatedAt, FixedNow.AddDays(-SampleDataSeeder.DefaultDays), FixedNow);
            if (ncr.Status == NonconformanceStatus.Closed)
                Assert.NotNull(ncr.ClosedAt);
        }
    }

    [Fact]
    public void BuildSampleQualityData_EmptyDevices_ReturnsEmpty()
    {
        var data = SampleDataSeeder.BuildSampleQualityData([], FixedNow);
        Assert.Empty(data.Inspections);
        Assert.Empty(data.StandaloneNcrs);
    }

    [Fact]
    public void BuildLiveQualityData_ProducesRequestedBundles_ForGivenDevicesOnly()
    {
        var devices = Devices(3);
        var data = SampleDataSeeder.BuildLiveQualityData(devices, count: 2, seed: 7, now: FixedNow);

        Assert.Equal(2, data.InspectionCount);
        Assert.Empty(data.StandaloneNcrs);
        Assert.All(data.Inspections, b =>
        {
            Assert.Contains(b.Inspection.DeviceId, devices.Select(d => d.Id));
            Assert.Equal(FixedNow.Date, b.Inspection.CreatedAt.Date);
        });
    }
}
