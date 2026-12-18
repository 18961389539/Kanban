using System.IO;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using Kanban.Contracts.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MainAPP.Tests.Integration;

/// <summary>
/// 质量体系仓储集成测试（真实临时 SQLite quality.db）：检验单/检验项/测量值往返、判定重算、
/// 编号生成、关闭/删除级联、NCR 状态流转与概览统计（合格率、过程能力、趋势）。
/// </summary>
[Trait("Category", "Integration")]
[Trait("Speed", "Slow")]
[Trait("Requires", "Database")]
public sealed class QualityRepositoryTests : IDisposable
{
    private readonly string _tempDir;
    private readonly DatabaseProvider _db;
    private readonly QualityRepository _repo;

    public QualityRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "KanbanQuality_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        var settings = new AppSettings { ConfigDirectory = _tempDir };
        _db = new DatabaseProvider(settings);
        using (var ctx = _db.CreateQualityContext())
            ctx.Database.EnsureCreated();
        _repo = new QualityRepository(_db, NullLogger<QualityRepository>.Instance);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, true);
        }
        catch
        {
            // 临时目录清理失败不影响测试结论
        }
    }

    private static QualityInspectionDto NewInspection(
        string deviceId = "dev-1",
        string? deviceName = "装配线1号",
        QualityInspectionType type = QualityInspectionType.IPQC,
        params QualityInspectionItemDto[] items) => new()
    {
        DeviceId = deviceId,
        DeviceName = deviceName ?? "",
        Type = type,
        ProductCode = "P-100",
        BatchNo = "B-2026-01",
        Sn = "SN-0001",
        Inspector = "tester",
        Items = items.ToList(),
    };

    private static QualityInspectionItemDto Item(
        string name,
        double? lsl,
        double? usl,
        params double[] measurements) => new()
    {
        ItemName = name,
        Unit = "mm",
        Nominal = (lsl.HasValue && usl.HasValue) ? (lsl + usl) / 2 : null,
        LowerLimit = lsl,
        UpperLimit = usl,
        Measurements = measurements.ToList(),
    };

    [Fact]
    public void UpsertInspection_GeneratesNumber_ComputesResultAndRoundTripsItems()
    {
        var saved = _repo.UpsertInspection(NewInspection(items:
        [
            Item("外径", 9.8, 10.2, 10.0, 10.05, 9.95),
            Item("长度", 4.8, 5.2, 5.0),
        ]));

        Assert.True(saved.Id > 0);
        Assert.StartsWith($"QI-{DateTime.Now:yyyyMMdd}-", saved.InspectionNo);
        Assert.Equal(QualityInspectionStatus.Open, saved.Status);
        Assert.Equal(QualityInspectionResult.Pass, saved.Result);
        Assert.Equal(3, saved.SampleSize); // 自动取测量值最多的检验项样本数
        Assert.Equal(2, saved.Items.Count);
        Assert.Equal([10.0, 10.05, 9.95], saved.Items[0].Measurements);
        Assert.Equal(QualityInspectionResult.Pass, saved.Items[0].Result);

        var loaded = _repo.GetInspection(saved.Id);
        Assert.NotNull(loaded);
        Assert.Equal(saved.InspectionNo, loaded!.InspectionNo);
        Assert.Equal(saved.Items.Count, loaded.Items.Count);
        Assert.Equal([5.0], loaded.Items[1].Measurements);
    }

    [Fact]
    public void UpsertInspection_SecondInSameDay_IncrementsSequence()
    {
        var first = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5)]));
        var second = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 6)]));

        Assert.EndsWith("-001", first.InspectionNo);
        Assert.EndsWith("-002", second.InspectionNo);
    }

    [Fact]
    public void UpsertInspection_OutOfSpecMeasurement_MarksFail()
    {
        var saved = _repo.UpsertInspection(NewInspection(items:
        [
            Item("外径", 9.8, 10.2, 10.0),
            Item("长度", 4.8, 5.2, 5.5),
        ]));

        Assert.Equal(QualityInspectionResult.Fail, saved.Result);
        Assert.Equal(QualityInspectionResult.Pass, saved.Items[0].Result);
        Assert.Equal(QualityInspectionResult.Fail, saved.Items[1].Result);
    }

    [Fact]
    public void UpsertInspection_NoMeasurements_MarksPending()
    {
        var saved = _repo.UpsertInspection(NewInspection(items:
        [
            new QualityInspectionItemDto { ItemName = "外观", Measurements = [] },
        ]));

        Assert.Equal(QualityInspectionResult.Pending, saved.Result);
        Assert.Equal(0, saved.SampleSize);
    }

    [Fact]
    public void UpsertInspection_Update_ReplacesItemsAndRecomputesResult()
    {
        var saved = _repo.UpsertInspection(NewInspection(items: [Item("外径", 9.8, 10.2, 11.0)]));
        Assert.Equal(QualityInspectionResult.Fail, saved.Result);

        var updated = _repo.UpsertInspection(saved with
        {
            Items = [Item("外径", 9.8, 10.2, 10.0, 10.1)],
            Remark = "复测合格",
        });

        Assert.Equal(saved.Id, updated.Id);
        Assert.Equal(saved.InspectionNo, updated.InspectionNo);
        Assert.Equal(QualityInspectionResult.Pass, updated.Result);
        Assert.Single(updated.Items);
        Assert.Equal(2, updated.Items[0].Measurements.Count);
        Assert.Equal("复测合格", updated.Remark);

        using var ctx = _db.CreateQualityContext();
        Assert.Equal(1, ctx.Inspections.Count());
        Assert.Equal(1, ctx.InspectionItems.Count());
        Assert.Equal(2, ctx.Measurements.Count());
    }

    [Fact]
    public void CloseInspection_SetsClosedStatusAndTimestamp()
    {
        var saved = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5)]));

        var closed = _repo.CloseInspection(saved.Id);

        Assert.NotNull(closed);
        Assert.Equal(QualityInspectionStatus.Closed, closed!.Status);
        Assert.NotNull(closed.ClosedAt);
        Assert.Null(_repo.CloseInspection(99999));
    }

    [Fact]
    public void DeleteInspection_CascadesItemsAndMeasurements()
    {
        var saved = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5, 6)]));

        Assert.True(_repo.DeleteInspection(saved.Id));
        Assert.Null(_repo.GetInspection(saved.Id));
        using var ctx = _db.CreateQualityContext();
        Assert.Equal(0, ctx.Inspections.Count());
        Assert.Equal(0, ctx.InspectionItems.Count());
        Assert.Equal(0, ctx.Measurements.Count());
        Assert.False(_repo.DeleteInspection(saved.Id));
    }

    [Fact]
    public void QueryInspections_FiltersByDeviceTypeKeywordAndPaging()
    {
        _repo.UpsertInspection(NewInspection("dev-1", "设备1", QualityInspectionType.IPQC,
            items: [Item("A", 0, 10, 5)]));
        _repo.UpsertInspection(NewInspection("dev-1", "设备1", QualityInspectionType.FQC,
            items: [Item("B", 0, 10, 5)]));
        var other = _repo.UpsertInspection(NewInspection("dev-2", "设备2", QualityInspectionType.IPQC,
            items: [Item("C", 0, 10, 20)]));

        var byDevice = _repo.QueryInspections(new QualityInspectionQueryRequest { DeviceId = "dev-1" });
        Assert.Equal(2, byDevice.Total);

        var byType = _repo.QueryInspections(new QualityInspectionQueryRequest { Type = QualityInspectionType.FQC });
        Assert.Equal(1, byType.Total);
        Assert.Equal(QualityInspectionType.FQC, byType.Items[0].Type);

        var byKeyword = _repo.QueryInspections(new QualityInspectionQueryRequest { Keyword = other.InspectionNo });
        Assert.Equal(1, byKeyword.Total);
        Assert.Equal(other.Id, byKeyword.Items[0].Id);

        var paged = _repo.QueryInspections(new QualityInspectionQueryRequest { Page = 2, PageSize = 2 });
        Assert.Equal(3, paged.Total);
        Assert.Single(paged.Items);

        var statusFiltered = _repo.QueryInspections(new QualityInspectionQueryRequest
        {
            Status = QualityInspectionStatus.Open,
        });
        Assert.Equal(3, statusFiltered.Total);
    }

    [Fact]
    public void Nonconformance_UpsertGeneratesNumber_AndStatusTransitionsPersist()
    {
        var created = _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DeviceName = "设备1",
            DefectName = "划伤",
            Description = "表面可见划伤",
            Severity = NonconformanceSeverity.Major,
            Qty = 3,
            Disposition = NonconformanceDisposition.Pending,
            Status = NonconformanceStatus.Open,
            CreatedBy = "tester",
        });

        Assert.True(created.Id > 0);
        Assert.StartsWith($"NCR-{DateTime.Now:yyyyMMdd}-", created.NcrNo);
        Assert.Null(created.ClosedAt);

        var inProgress = _repo.UpdateNonconformanceStatus(
            created.Id, NonconformanceStatus.InProgress, NonconformanceDisposition.Rework, "刀具磨损", "更换刀具");
        Assert.NotNull(inProgress);
        Assert.Equal(NonconformanceStatus.InProgress, inProgress!.Status);
        Assert.Equal(NonconformanceDisposition.Rework, inProgress.Disposition);
        Assert.Equal("刀具磨损", inProgress.RootCause);
        Assert.Equal("更换刀具", inProgress.Action);
        Assert.Null(inProgress.ClosedAt);

        var closed = _repo.UpdateNonconformanceStatus(created.Id, NonconformanceStatus.Closed, null, null, null);
        Assert.Equal(NonconformanceStatus.Closed, closed!.Status);
        Assert.NotNull(closed.ClosedAt);
        Assert.Equal(NonconformanceDisposition.Rework, closed.Disposition); // 未传处置时保留原值
        Assert.Null(_repo.UpdateNonconformanceStatus(99999, NonconformanceStatus.Closed, null, null, null));

        var queried = _repo.QueryNonconformances(new NonconformanceQueryRequest { Keyword = "划伤" });
        Assert.Equal(1, queried.Total);
        Assert.Equal("划伤", queried.Items[0].DefectName);
    }

    [Fact]
    public void Nonconformance_UpdateWithoutStatusClosed_ClearsClosedAt()
    {
        var created = _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DefectName = "划伤",
            Status = NonconformanceStatus.Closed,
        });
        Assert.NotNull(created.ClosedAt);

        var reopened = _repo.UpdateNonconformanceStatus(created.Id, NonconformanceStatus.Open, null, null, null);
        Assert.Null(reopened!.ClosedAt);
    }

    [Fact]
    public void GetOverview_ComputesPassRate_Capability_AndTrends()
    {
        _repo.UpsertInspection(NewInspection("dev-1", "设备1", items: [Item("外径", 9.8, 10.2, 10.0, 10.05, 9.95)]));
        _repo.UpsertInspection(NewInspection("dev-1", "设备1", items: [Item("外径", 9.8, 10.2, 10.8)]));
        _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DeviceName = "设备1",
            DefectName = "划伤",
            Qty = 2,
            Disposition = NonconformanceDisposition.Rework,
            Status = NonconformanceStatus.Open,
        });
        _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DeviceName = "设备1",
            DefectName = "划伤",
            Qty = 1,
            Disposition = NonconformanceDisposition.Scrap,
            Status = NonconformanceStatus.Closed,
        });

        var overview = _repo.GetOverview(new QualityOverviewRequest
        {
            From = DateTime.Today.AddDays(-6),
            To = DateTime.Now.AddHours(1),
        });

        Assert.Equal(2, overview.InspectionCount);
        Assert.Equal(1, overview.PassCount);
        Assert.Equal(1, overview.FailCount);
        Assert.Equal(0, overview.PendingCount);
        Assert.Equal(0.5, overview.PassRate, 9);
        Assert.Equal(2, overview.OpenInspectionCount);
        Assert.Equal(2, overview.NonconformanceCount);
        Assert.Equal(1, overview.OpenNonconformanceCount);
        Assert.Equal(3, overview.NonconformanceQty);

        Assert.Contains(overview.DispositionStats, s => s.Name == nameof(NonconformanceDisposition.Rework) && s.Count == 1);
        Assert.Contains(overview.DispositionStats, s => s.Name == nameof(NonconformanceDisposition.Scrap) && s.Count == 1);
        Assert.Contains(overview.TopDefects, s => s.Name == "划伤" && s.Count == 3);

        var capability = Assert.Single(overview.Capabilities);
        Assert.Equal("设备1", capability.DeviceName);
        Assert.Equal("外径", capability.ItemName);
        Assert.Equal(4, capability.SampleCount);
        Assert.Equal(1, capability.OutOfSpecCount);
        Assert.NotNull(capability.Cpk);
        Assert.True(capability.Cpk < 1.0); // 含超差值，能力不足
        Assert.Equal(250_000, capability.EstimatedPpm);

        Assert.Equal(7, overview.Trend.Count); // 7 天窗口补零为连续日期
        Assert.Equal(2, overview.Trend.Sum(p => p.Inspections));
        Assert.Equal(2, overview.Trend.Sum(p => p.Nonconformances));
    }

    [Fact]
    public void GetOverview_DeviceFilter_ScopesAllStatistics()
    {
        _repo.UpsertInspection(NewInspection("dev-1", "设备1", items: [Item("A", 0, 10, 5)]));
        _repo.UpsertInspection(NewInspection("dev-2", "设备2", items: [Item("A", 0, 10, 20)]));
        _repo.UpsertNonconformance(new NonconformanceDto { DeviceId = "dev-2", DefectName = "气孔" });

        var overview = _repo.GetOverview(new QualityOverviewRequest
        {
            From = DateTime.Today,
            To = DateTime.Now.AddHours(1),
            DeviceId = "dev-1",
        });

        Assert.Equal(1, overview.InspectionCount);
        Assert.Equal(1.0, overview.PassRate, 9);
        Assert.Equal(0, overview.NonconformanceCount);
    }

    [Fact]
    public void GetOverview_ExcludesVoidedInspections()
    {
        var saved = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 20)]));
        _repo.UpsertInspection(saved with { Status = QualityInspectionStatus.Void });

        var overview = _repo.GetOverview(new QualityOverviewRequest
        {
            From = DateTime.Today,
            To = DateTime.Now.AddHours(1),
        });

        Assert.Equal(0, overview.InspectionCount);
        Assert.Equal(0, overview.PassRate);
    }

    [Fact]
    public void UpsertInspection_MissingDeviceId_Throws()
    {
        var dto = NewInspection(deviceId: " ");
        Assert.Throws<ArgumentException>(() => _repo.UpsertInspection(dto));
    }

    [Fact]
    public void UpsertInspection_UpdateMissing_ThrowsKeyNotFound()
    {
        var dto = NewInspection(items: [Item("A", 0, 10, 5)]) with { Id = 12345 };
        Assert.Throws<KeyNotFoundException>(() => _repo.UpsertInspection(dto));
    }

    [Fact]
    public void UpsertNonconformance_TrimsFieldsAndDefaultsQtyToOne()
    {
        var saved = _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = " dev-1 ",
            DefectName = "  毛刺  ",
            Qty = 0,
            BatchNo = "  ",
        });

        Assert.Equal("dev-1", saved.DeviceId);
        Assert.Equal("毛刺", saved.DefectName);
        Assert.Equal(1, saved.Qty);
        Assert.Null(saved.BatchNo);
    }

    [Fact]
    public void UpsertInspection_HistoricalCreatedAt_BackfillsTimestampAndDailyNumber()
    {
        var historical = new DateTime(2026, 11, 15, 9, 30, 0);
        var first = _repo.UpsertInspection(
            NewInspection(items: [Item("外径", 9.8, 10.2, 10.0)]) with { CreatedAt = historical });

        Assert.Equal(historical, first.CreatedAt);
        Assert.StartsWith("QI-20261115-", first.InspectionNo);

        // 同一历史日期第二张 → 当日序号递增，时间戳仍按传入值落库
        var second = _repo.UpsertInspection(
            NewInspection(items: [Item("外径", 9.8, 10.2, 10.1)]) with { CreatedAt = historical.AddHours(3) });
        Assert.Equal(historical.AddHours(3), second.CreatedAt);
        Assert.StartsWith("QI-20261115-", second.InspectionNo);
        Assert.NotEqual(first.InspectionNo, second.InspectionNo);

        // 关闭状态未传 ClosedAt 时回退为历史创建时间（而非 now）
        var closed = _repo.UpsertInspection(
            NewInspection(items: [Item("外径", 9.8, 10.2, 9.9)]) with
            {
                CreatedAt = historical,
                Status = QualityInspectionStatus.Closed,
            });
        Assert.Equal(historical, closed.ClosedAt);

        // 不传时间戳的正常录入行为不变：单号落在今天
        var today = _repo.UpsertInspection(NewInspection(items: [Item("外径", 9.8, 10.2, 10.0)]));
        Assert.StartsWith($"QI-{DateTime.Now:yyyyMMdd}-", today.InspectionNo);
        Assert.Equal(DateTime.Now.Date, today.CreatedAt.Date);
    }

    [Fact]
    public void UpsertNonconformance_HistoricalCreatedAt_BackfillsTimestampAndDailyNumber()
    {
        var historical = new DateTime(2026, 11, 10, 14, 0, 0);
        var first = _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DefectName = "划伤",
            Status = NonconformanceStatus.Closed,
            CreatedAt = historical,
        });

        Assert.Equal(historical, first.CreatedAt);
        Assert.StartsWith("NCR-20261110-", first.NcrNo);
        Assert.Equal(historical, first.ClosedAt); // 未传 ClosedAt 回退为历史创建时间

        var second = _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DefectName = "毛刺",
            Status = NonconformanceStatus.Open,
            CreatedAt = historical.AddHours(2),
        });
        Assert.Equal(historical.AddHours(2), second.CreatedAt);
        Assert.StartsWith("NCR-20261110-", second.NcrNo);
        Assert.NotEqual(first.NcrNo, second.NcrNo);
        Assert.Null(second.ClosedAt);
    }
}
