using System.IO;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using Kanban.Contracts.Metrics;
using Microsoft.Data.Sqlite;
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
            SampleSize = 0, // 0 = 按检验项测量次数自动取值
            Remark = "复测合格",
        });

        Assert.Equal(saved.Id, updated.Id);
        Assert.Equal(saved.InspectionNo, updated.InspectionNo);
        Assert.Equal(QualityInspectionResult.Pass, updated.Result);
        Assert.Equal(2, updated.SampleSize);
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
            Owner = "质量工程师",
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

    // ──────────── P0 数据完整性：检验单锁定 / 作废 / 删除守卫 ────────────

    [Fact]
    public void UpsertInspection_UpdateClosed_Throws()
    {
        var saved = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5)]));
        _repo.CloseInspection(saved.Id);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            _repo.UpsertInspection(saved with { Remark = "改判" }));
        Assert.Contains("Closed", ex.Message);
    }

    [Fact]
    public void UpsertInspection_UpdateVoided_Throws()
    {
        var saved = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5)]));
        _repo.VoidInspection(saved.Id);

        Assert.Throws<InvalidOperationException>(() =>
            _repo.UpsertInspection(saved with { Remark = "改判" }));
    }

    [Fact]
    public void CloseInspection_PendingResult_Throws()
    {
        var saved = _repo.UpsertInspection(NewInspection(items:
        [
            new QualityInspectionItemDto { ItemName = "外观", Measurements = [] },
        ]));
        Assert.Equal(QualityInspectionResult.Pending, saved.Result);

        var ex = Assert.Throws<InvalidOperationException>(() => _repo.CloseInspection(saved.Id));
        Assert.Contains("Pending", ex.Message);
    }

    [Fact]
    public void CloseInspection_AlreadyClosed_IsIdempotent_AndVoidRejected()
    {
        var saved = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5)]));
        var closed = _repo.CloseInspection(saved.Id);
        var again = _repo.CloseInspection(saved.Id);
        Assert.Equal(closed!.ClosedAt, again!.ClosedAt);

        _repo.VoidInspection(saved.Id);
        Assert.Throws<InvalidOperationException>(() => _repo.CloseInspection(saved.Id));
    }

    [Fact]
    public void VoidInspection_SetsVoidAndExcludesFromOverview_AndIsIdempotent()
    {
        var saved = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 20)]));
        var voided = _repo.VoidInspection(saved.Id);

        Assert.NotNull(voided);
        Assert.Equal(QualityInspectionStatus.Void, voided!.Status);
        Assert.NotNull(voided.ClosedAt);
        var again = _repo.VoidInspection(saved.Id);
        Assert.Equal(voided.ClosedAt, again!.ClosedAt);
        Assert.Null(_repo.VoidInspection(99999));

        var overview = _repo.GetOverview(new QualityOverviewRequest
        {
            From = DateTime.Today,
            To = DateTime.Now.AddHours(1),
        });
        Assert.Equal(0, overview.InspectionCount);
    }

    [Fact]
    public void DeleteInspection_ClosedOrVoided_Throws()
    {
        var saved = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5)]));
        _repo.CloseInspection(saved.Id);
        Assert.Throws<InvalidOperationException>(() => _repo.DeleteInspection(saved.Id));

        var saved2 = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5)]));
        _repo.VoidInspection(saved2.Id);
        Assert.Throws<InvalidOperationException>(() => _repo.DeleteInspection(saved2.Id));
        Assert.NotNull(_repo.GetInspection(saved.Id));
        Assert.NotNull(_repo.GetInspection(saved2.Id));
    }

    [Fact]
    public void DeleteInspection_DetachesLinkedNonconformance()
    {
        var saved = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 20)]));
        var ncr = _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DefectName = "超差",
            InspectionId = saved.Id,
            ItemName = "A",
            Status = NonconformanceStatus.Open,
        });

        Assert.True(_repo.DeleteInspection(saved.Id));

        var after = _repo.QueryNonconformances(new NonconformanceQueryRequest()).Items.Single(x => x.Id == ncr.Id);
        Assert.Null(after.InspectionId);
    }

    // ──────────── P0 数据完整性：NCR 关闭校验与状态机 ────────────

    [Fact]
    public void Nonconformance_Close_RequiresDispositionRootCauseActionAndOwner()
    {
        NonconformanceDto NewOpen(string defect) => _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DefectName = defect,
            Status = NonconformanceStatus.Open,
        });

        var a = NewOpen("A");
        Assert.Throws<InvalidOperationException>(() =>
            _repo.UpdateNonconformanceStatus(a.Id, NonconformanceStatus.Closed, NonconformanceDisposition.Pending, "原因", "措施", "张三"));

        var b = NewOpen("B");
        Assert.Throws<InvalidOperationException>(() =>
            _repo.UpdateNonconformanceStatus(b.Id, NonconformanceStatus.Closed, NonconformanceDisposition.Rework, null, "措施", "张三"));

        var c = NewOpen("C");
        Assert.Throws<InvalidOperationException>(() =>
            _repo.UpdateNonconformanceStatus(c.Id, NonconformanceStatus.Closed, NonconformanceDisposition.Rework, "原因", null, "张三"));

        var d = NewOpen("D");
        Assert.Throws<InvalidOperationException>(() =>
            _repo.UpdateNonconformanceStatus(d.Id, NonconformanceStatus.Closed, NonconformanceDisposition.Rework, "原因", "措施", null));

        // 失败的关闭不改变状态
        Assert.All(_repo.QueryNonconformances(new NonconformanceQueryRequest()).Items,
            x => Assert.Equal(NonconformanceStatus.Open, x.Status));

        // 补齐必填项（含 owner 参数透传）后可关闭
        var closed = _repo.UpdateNonconformanceStatus(
            d.Id, NonconformanceStatus.Closed, NonconformanceDisposition.Rework, "原因", "措施", "张三");
        Assert.Equal(NonconformanceStatus.Closed, closed!.Status);
        Assert.Equal("张三", closed.Owner);
        Assert.Equal("原因", closed.RootCause);
        Assert.Equal("措施", closed.Action);
        Assert.Equal(NonconformanceDisposition.Rework, closed.Disposition);
        Assert.NotNull(closed.ClosedAt);
    }

    [Fact]
    public void Nonconformance_ClosedToInProgress_Throws_ReopenToOpenAllowed()
    {
        var created = _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DefectName = "划伤",
            Status = NonconformanceStatus.InProgress,
            Disposition = NonconformanceDisposition.Rework,
            RootCause = "刀具磨损",
            Action = "更换刀具",
            Owner = "张三",
        });
        _repo.UpdateNonconformanceStatus(created.Id, NonconformanceStatus.Closed, null, null, null);

        Assert.Throws<InvalidOperationException>(() =>
            _repo.UpdateNonconformanceStatus(created.Id, NonconformanceStatus.InProgress, null, null, null));

        var reopened = _repo.UpdateNonconformanceStatus(created.Id, NonconformanceStatus.Open, null, null, null);
        Assert.Equal(NonconformanceStatus.Open, reopened!.Status);
        Assert.Null(reopened.ClosedAt);
    }

    [Fact]
    public void UpsertNonconformance_UpdateClosed_Throws_AndTransitionToClosedRequiresFields()
    {
        var created = _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DefectName = "划伤",
            Status = NonconformanceStatus.Open,
        });

        // 保存入口直接置 Closed 也须满足关闭必填校验
        Assert.Throws<InvalidOperationException>(() =>
            _repo.UpsertNonconformance(created with
            {
                Status = NonconformanceStatus.Closed,
                Disposition = NonconformanceDisposition.Rework,
            }));

        var closed = _repo.UpsertNonconformance(created with
        {
            Status = NonconformanceStatus.Closed,
            Disposition = NonconformanceDisposition.Rework,
            RootCause = "原因",
            Action = "措施",
            Owner = "张三",
        });
        Assert.Equal(NonconformanceStatus.Closed, closed.Status);

        // 已关闭记录锁定，不可再经保存入口编辑
        Assert.Throws<InvalidOperationException>(() =>
            _repo.UpsertNonconformance(closed with { DefectName = "改判" }));
    }

    // ──────────── P1：筛选 / SPC / 能力截断 / 抽样字段 / 并发 / 校验 ────────────

    [Fact]
    public void QueryInspections_UnclosedOnly_ReturnsOpenOnly()
    {
        var open = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5)]));
        var closed = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5)]));
        _repo.CloseInspection(closed.Id);
        var voided = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5)]));
        _repo.VoidInspection(voided.Id);

        var unclosed = _repo.QueryInspections(new QualityInspectionQueryRequest { UnclosedOnly = true });

        Assert.Equal(1, unclosed.Total);
        Assert.Equal(open.Id, unclosed.Items[0].Id);

        var all = _repo.QueryInspections(new QualityInspectionQueryRequest());
        Assert.Equal(3, all.Total);
    }

    [Fact]
    public void QueryNonconformances_FiltersByInspectionId_UnclosedOnly_AndItemKeyword()
    {
        var inspection = _repo.UpsertInspection(NewInspection(items: [Item("长度", 4.8, 5.2, 5.5)]));
        var linkedOpen = _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DefectName = "长度超差",
            ItemName = "长度",
            InspectionId = inspection.Id,
            Status = NonconformanceStatus.Open,
        });
        var linkedClosed = _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DefectName = "外观划伤",
            ItemName = "外观",
            InspectionId = inspection.Id,
            Status = NonconformanceStatus.Open,
        });
        _repo.UpdateNonconformanceStatus(
            linkedClosed.Id, NonconformanceStatus.InProgress, NonconformanceDisposition.Rework, null, null);
        _repo.UpdateNonconformanceStatus(
            linkedClosed.Id, NonconformanceStatus.Closed, NonconformanceDisposition.Rework, "原因", "措施", "张三");
        var standalone = _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DefectName = "气孔",
            Status = NonconformanceStatus.Open,
        });

        var byInspection = _repo.QueryNonconformances(new NonconformanceQueryRequest { InspectionId = inspection.Id });
        Assert.Equal(2, byInspection.Total);
        Assert.DoesNotContain(byInspection.Items, x => x.Id == standalone.Id);

        var unclosedLinked = _repo.QueryNonconformances(new NonconformanceQueryRequest
        {
            InspectionId = inspection.Id,
            UnclosedOnly = true,
        });
        Assert.Equal(1, unclosedLinked.Total);
        Assert.Equal(linkedOpen.Id, unclosedLinked.Items[0].Id);

        var unclosedAll = _repo.QueryNonconformances(new NonconformanceQueryRequest { UnclosedOnly = true });
        Assert.Equal(2, unclosedAll.Total);
        Assert.DoesNotContain(unclosedAll.Items, x => x.Id == linkedClosed.Id);

        // 关键字覆盖检验项名称（ItemName）
        var byItemKeyword = _repo.QueryNonconformances(new NonconformanceQueryRequest { Keyword = "长度" });
        Assert.Equal(1, byItemKeyword.Total);
        Assert.Equal(linkedOpen.Id, byItemKeyword.Items[0].Id);
    }

    [Fact]
    public void UpsertInspection_RoundTripsSamplingFields_AndDerivesSampleSize()
    {
        var saved = _repo.UpsertInspection(NewInspection(items: [Item("外径", 9.8, 10.2, 10.0, 10.1, 9.9)]) with
        {
            SampleSize = 0,
            LotSize = 500,
            Aql = 1.0,
            AcceptanceNumber = 10,
            RejectionNumber = 11,
        });

        Assert.Equal(3, saved.SampleSize);
        Assert.Equal(500, saved.LotSize);
        Assert.Equal(1.0, saved.Aql);
        Assert.Equal(10, saved.AcceptanceNumber);
        Assert.Equal(11, saved.RejectionNumber);

        var loaded = _repo.GetInspection(saved.Id);
        Assert.NotNull(loaded);
        Assert.Equal(500, loaded!.LotSize);
        Assert.Equal(1.0, loaded.Aql);
        Assert.Equal(10, loaded.AcceptanceNumber);
        Assert.Equal(11, loaded.RejectionNumber);
        Assert.Equal(3, loaded.SampleSize);
    }

    [Fact]
    public void UpsertInspection_ValidationRejectsInvalidSpecTraceabilityAndLimits()
    {
        // 规格下限 >= 规格上限
        Assert.Throws<ArgumentException>(() => _repo.UpsertInspection(NewInspection(items:
        [
            new QualityInspectionItemDto { ItemName = "A", Nominal = 5, LowerLimit = 6, UpperLimit = 5, Measurements = [5.5] },
        ])));

        // FQC / OQC 必须可追溯（批次号或 SN）
        var noTrace = NewInspection(type: QualityInspectionType.FQC, items: [Item("A", 0, 10, 5)]) with
        {
            BatchNo = null,
            Sn = null,
        };
        Assert.Throws<ArgumentException>(() => _repo.UpsertInspection(noTrace));

        // 样本量大于批量
        Assert.Throws<ArgumentException>(() => _repo.UpsertInspection(
            NewInspection(items: [Item("A", 0, 10, 5)]) with { SampleSize = 10, LotSize = 5 }));

        // 样本量小于测量次数
        Assert.Throws<ArgumentException>(() => _repo.UpsertInspection(
            NewInspection(items: [Item("A", 0, 10, 5, 6)]) with { SampleSize = 1 }));

        // Ac / Re 不成对
        Assert.Throws<ArgumentException>(() => _repo.UpsertInspection(
            NewInspection(items: [Item("A", 0, 10, 5)]) with { LotSize = 100, Aql = 1.0, AcceptanceNumber = 2, RejectionNumber = 4 }));

        // 标称值超出规格限
        Assert.Throws<ArgumentException>(() => _repo.UpsertInspection(NewInspection(items:
        [
            new QualityInspectionItemDto { ItemName = "A", Nominal = 12, LowerLimit = 0, UpperLimit = 10, Measurements = [5] },
        ])));

        // 检验项数量超上限
        var items = Enumerable.Range(0, 101)
            .Select(i => new QualityInspectionItemDto
            {
                ItemName = $"I{i}", LowerLimit = 0, UpperLimit = 10, Nominal = 5, Measurements = [5],
            })
            .ToArray();
        Assert.Throws<ArgumentException>(() => _repo.UpsertInspection(NewInspection(items: items)));
    }

    [Fact]
    public void UpsertInspection_StaleUpdatedAt_ThrowsConcurrencyConflict()
    {
        var saved = _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5)]));
        Assert.NotEqual(default, saved.UpdatedAt);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            _repo.UpsertInspection(saved with
            {
                UpdatedAt = saved.UpdatedAt.AddMinutes(-1),
                Remark = "他人修改前的旧副本",
            }));
        Assert.Contains("modified by another user", ex.Message);

        // 携带最新 UpdatedAt 可正常保存
        var updated = _repo.UpsertInspection(saved with { Remark = "正常保存" });
        Assert.Equal("正常保存", updated.Remark);
    }

    [Fact]
    public void UpsertNonconformance_StaleUpdatedAt_ThrowsConcurrencyConflict()
    {
        var created = _repo.UpsertNonconformance(new NonconformanceDto
        {
            DeviceId = "dev-1",
            DefectName = "划伤",
            Status = NonconformanceStatus.Open,
        });
        Assert.NotEqual(default, created.UpdatedAt);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            _repo.UpsertNonconformance(created with
            {
                UpdatedAt = created.UpdatedAt.AddMinutes(-1),
                DefectName = "旧副本",
            }));
        Assert.Contains("modified by another user", ex.Message);

        var updated = _repo.UpsertNonconformance(created with { DefectName = "新划伤" });
        Assert.Equal("新划伤", updated.DefectName);
    }

    [Fact]
    public void GetSpcChart_ComputesControlChart_AndReturnsNullWithoutData()
    {
        _repo.UpsertInspection(NewInspection("dev-1", "设备1", items: [Item("外径", 9.8, 10.2, 10.0, 10.1, 9.9)]));
        _repo.UpsertInspection(NewInspection("dev-1", "设备1", items: [Item("外径", 9.8, 10.2, 10.0)]));
        // 仅作废单包含该检验项 → 无有效数据
        var voided = _repo.UpsertInspection(NewInspection("dev-1", "设备1", items: [Item("长度", 4.8, 5.2, 5.0)]));
        _repo.VoidInspection(voided.Id);

        var chart = _repo.GetSpcChart(new QualitySpcChartRequest
        {
            DeviceId = "dev-1",
            ItemName = "外径",
            From = DateTime.Today.AddDays(-1),
            To = DateTime.Today.AddDays(1),
        });

        Assert.NotNull(chart);
        Assert.Equal("设备1", chart!.DeviceName);
        Assert.Equal("mm", chart.Unit);
        Assert.Equal(9.8, chart.LowerLimit);
        Assert.Equal(10.2, chart.UpperLimit);
        Assert.Equal(4, chart.SampleCount);
        Assert.Equal([10.0, 10.1, 9.9, 10.0], chart.Values);
        Assert.Equal(10.0, chart.CenterLine, 6);
        Assert.True(chart.UpperControlLimit > chart.CenterLine);
        Assert.True(chart.LowerControlLimit < chart.CenterLine);
        Assert.True(chart.MovingRangeAverage > 0);
        Assert.True(chart.MovingRangeUpperControlLimit > chart.MovingRangeAverage);
        Assert.Equal(4, chart.Points.Count);
        Assert.Equal(Enumerable.Range(0, 4), chart.Points.Select(p => p.Index));

        Assert.Null(_repo.GetSpcChart(new QualitySpcChartRequest { DeviceId = "dev-1", ItemName = "长度" }));
        Assert.Null(_repo.GetSpcChart(new QualitySpcChartRequest { DeviceId = "missing", ItemName = "外径" }));
        Assert.Null(_repo.GetSpcChart(new QualitySpcChartRequest { DeviceId = "dev-1", ItemName = " " }));
    }

    [Fact]
    public void GetOverview_CapabilityTotal_TracksAllRowsWhenTruncated()
    {
        var items = Enumerable.Range(0, 13)
            .Select(i => Item($"I{i:00}", 0, 10, 5))
            .ToArray();
        _repo.UpsertInspection(NewInspection("dev-1", "设备1", items: items));

        var overview = _repo.GetOverview(new QualityOverviewRequest
        {
            From = DateTime.Today.AddDays(-1),
            To = DateTime.Today.AddDays(1),
        });

        Assert.Equal(12, overview.Capabilities.Count); // 最多展示 12 行
        Assert.Equal(13, overview.CapabilityTotal);
    }

    [Fact]
    public void UpsertInspection_DuplicateNumber_IsRejected_OnCreateAndUpdate()
    {
        var first = _repo.UpsertInspection(
            NewInspection(items: [Item("A", 0, 10, 5)]) with { InspectionNo = "QI-FIXED-001" });

        var createEx = Assert.Throws<InvalidOperationException>(() =>
            _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5)]) with { InspectionNo = "QI-FIXED-001" }));
        Assert.Contains("already exists", createEx.Message);

        var second = _repo.UpsertInspection(
            NewInspection(items: [Item("A", 0, 10, 5)]) with { InspectionNo = "QI-FIXED-002" });
        var updateEx = Assert.Throws<InvalidOperationException>(() =>
            _repo.UpsertInspection(second with { InspectionNo = first.InspectionNo }));
        Assert.Contains("already exists", updateEx.Message);

        // 自身编号原样回写不算冲突
        var updated = _repo.UpsertInspection(second with { Remark = "原号保存" });
        Assert.Equal("QI-FIXED-002", updated.InspectionNo);
    }

    [Fact]
    public void UpsertNonconformance_DuplicateNumber_IsRejected_OnCreateAndUpdate()
    {
        var first = _repo.UpsertNonconformance(new NonconformanceDto
        {
            NcrNo = "NCR-FIXED-001",
            DeviceId = "dev-1",
            DefectName = "划伤",
        });

        var createEx = Assert.Throws<InvalidOperationException>(() =>
            _repo.UpsertNonconformance(new NonconformanceDto
            {
                NcrNo = "NCR-FIXED-001",
                DeviceId = "dev-1",
                DefectName = "划伤",
            }));
        Assert.Contains("already exists", createEx.Message);

        var second = _repo.UpsertNonconformance(new NonconformanceDto
        {
            NcrNo = "NCR-FIXED-002",
            DeviceId = "dev-1",
            DefectName = "划伤",
        });
        var updateEx = Assert.Throws<InvalidOperationException>(() =>
            _repo.UpsertNonconformance(second with { NcrNo = first.NcrNo }));
        Assert.Contains("already exists", updateEx.Message);
    }

    [Fact]
    public void EnsureCreatedAll_LegacyQualityDatabase_DedupesNumbersAndCreatesUniqueIndex()
    {
        _repo.UpsertInspection(NewInspection(items: [Item("A", 0, 10, 5)]) with { InspectionNo = "QI-LEGACY-001" });
        _repo.UpsertNonconformance(new NonconformanceDto
        {
            NcrNo = "NCR-LEGACY-001",
            DeviceId = "dev-1",
            DefectName = "划伤",
        });

        // 模拟旧库：仅有普通索引且已存在重复编号
        var now = DateTime.Now;
        using (var ctx = _db.CreateQualityContext())
        {
            ctx.Database.ExecuteSqlRaw("DROP INDEX IF EXISTS \"IX_Inspections_InspectionNo\"");
            ctx.Database.ExecuteSqlRaw("DROP INDEX IF EXISTS \"IX_Nonconformances_NcrNo\"");
            ctx.Database.ExecuteSqlInterpolated($@"
                INSERT INTO ""Inspections"" (""InspectionNo"", ""Type"", ""DeviceId"", ""DeviceName"", ""ProductCode"", ""SampleSize"", ""Status"", ""Result"", ""Inspector"", ""CreatedAt"", ""UpdatedAt"")
                VALUES ('QI-LEGACY-001', 1, 'dev-1', '', '', 0, 0, 0, '', {now}, {now})");
            ctx.Database.ExecuteSqlInterpolated($@"
                INSERT INTO ""Nonconformances"" (""NcrNo"", ""DeviceId"", ""DeviceName"", ""DefectName"", ""Severity"", ""Qty"", ""Disposition"", ""Status"", ""CreatedAt"", ""UpdatedAt"")
                VALUES ('NCR-LEGACY-001', 'dev-1', '', '划伤', 0, 1, 0, 0, {now}, {now})");
        }

        new DatabaseProvider(new AppSettings { ConfigDirectory = _tempDir }).EnsureCreatedAll();

        using (var ctx = _db.CreateQualityContext())
        {
            var inspectionNumbers = ctx.Inspections.OrderBy(x => x.Id).Select(x => x.InspectionNo).ToList();
            Assert.Equal(2, inspectionNumbers.Count);
            Assert.Equal("QI-LEGACY-001", inspectionNumbers[0]);
            Assert.StartsWith("QI-LEGACY-001-", inspectionNumbers[1]);

            var ncrNumbers = ctx.Nonconformances.OrderBy(x => x.Id).Select(x => x.NcrNo).ToList();
            Assert.Equal(2, ncrNumbers.Count);
            Assert.Equal("NCR-LEGACY-001", ncrNumbers[0]);
            Assert.StartsWith("NCR-LEGACY-001-", ncrNumbers[1]);

            // 唯一索引已建立：再写入重复编号会被 SQLite 拦截
            Assert.Throws<SqliteException>(() => ctx.Database.ExecuteSqlInterpolated($@"
                INSERT INTO ""Inspections"" (""InspectionNo"", ""Type"", ""DeviceId"", ""DeviceName"", ""ProductCode"", ""SampleSize"", ""Status"", ""Result"", ""Inspector"", ""CreatedAt"", ""UpdatedAt"")
                VALUES ('QI-LEGACY-001', 1, 'dev-1', '', '', 0, 0, 0, '', {now}, {now})"));
            Assert.Throws<SqliteException>(() => ctx.Database.ExecuteSqlInterpolated($@"
                INSERT INTO ""Nonconformances"" (""NcrNo"", ""DeviceId"", ""DeviceName"", ""DefectName"", ""Severity"", ""Qty"", ""Disposition"", ""Status"", ""CreatedAt"", ""UpdatedAt"")
                VALUES ('NCR-LEGACY-001', 'dev-1', '', '划伤', 0, 1, 0, 0, {now}, {now})"));
        }
    }
}
