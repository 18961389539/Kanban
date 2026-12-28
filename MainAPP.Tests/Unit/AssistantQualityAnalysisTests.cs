using System.Globalization;
using System.IO;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using Kanban.Contracts.Metrics;
using MainAPP.Resources;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>
/// P1-05 AI 质量分析验收测试：
/// 10 个专项质量工具 + 不良率升高综合排查工具；覆盖工具目录注册、只读权限、
/// 缓存与 Broker 派发；每个结论都必须带样本量与置信区间，
/// 且不得把统计相关性直接说成故障原因。
/// </summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class AssistantQualityAnalysisTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 23, 22, 0, 0);

    /// <summary>「最近3天」→ 窗口 12-21 00:00 至 Now（Now 已是当天末尾）。</summary>
    private const string Period3Days = "{\"period\":\"最近3天\"}";

    private readonly string _dir;
    private readonly AppSettings _settings;

    public AssistantQualityAnalysisTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "kanban-quality-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _settings = new AppSettings { ConfigDirectory = _dir };
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch
        {
            // 临时目录清理失败不影响测试结果。
        }
    }

    private QualityAnalysisService NewService(FakeQualityData data) => new(data, _settings);

    /// <summary>产线样本只有 11 件的极小数据集：用于验证样本量不足时必须显式声明而不是给结论。</summary>
    private static FakeQualityData CreateTinyData()
    {
        var data = FixtureData.Create();
        data.Record = data.Record with
        {
            ProductionLogs =
            [
                new ProductionLog
                {
                    DeviceId = "dA", DeviceName = "设备A", ShiftName = "白班",
                    OkProduction = 10, NgProduction = 1,
                    Timestamp = new DateTime(2026, 12, 21, 8, 0, 0),
                },
                new ProductionLog
                {
                    DeviceId = "dA", DeviceName = "设备A", ShiftName = "白班",
                    OkProduction = 20, NgProduction = 2,
                    Timestamp = new DateTime(2026, 12, 21, 9, 0, 0),
                },
            ],
        };
        return data;
    }

    // ──────────── 验收 1：10 个质量工具全部注册，且对所有角色只读 ────────────

    [Fact]
    public void QualityTools_AreRegistered_AndReadOnlyForEveryRole()
    {
        var expected = new[]
        {
            AssistantQualityVocabulary.ToolQualityOverview,
            AssistantQualityVocabulary.ToolQueryInspections,
            AssistantQualityVocabulary.ToolQueryNcr,
            AssistantQualityVocabulary.ToolDefectPareto,
            AssistantQualityVocabulary.ToolQualityTrend,
            AssistantQualityVocabulary.ToolAnalyzeSpc,
            AssistantQualityVocabulary.ToolAnalyzeCpk,
            AssistantQualityVocabulary.ToolCompareRecipe,
            AssistantQualityVocabulary.ToolCompareShift,
            AssistantQualityVocabulary.ToolTraceBatch,
            AssistantQualityVocabulary.ToolDiagnoseRise,
        };
        Assert.Equal(11, expected.Length);

        foreach (var name in expected)
        {
            var spec = Assert.Single(AssistantToolCatalog.All, tool => tool.Name == name);
            Assert.Null(spec.RequiredRole);
            Assert.NotEmpty(spec.Description);
            Assert.Equal(AssistantActionLevel.L0, AssistantActionPolicy.Classify(name));

            var decision = AssistantActionPolicy.DecideTool(name);
            Assert.True(decision.Allowed, name);
            Assert.Equal(AssistantActionLevel.L0, decision.Level);

            foreach (var role in new[] { UserRole.Operator, UserRole.Engineer, UserRole.Admin })
                Assert.Contains(AssistantToolCatalog.ForRole(role), tool => tool.Name == name);
        }

        // 工具名不得与既有工具冲突。
        Assert.Equal(expected.Length, expected.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void QualityTools_AreCacheable_AndMappedToQualityProgressStep()
    {
        foreach (var name in AssistantQualityVocabulary.ToolNames)
        {
            Assert.True(AssistantQueryCache.IsCacheable(name), name);
            Assert.Equal("quality", AssistantProgressTracker.StepKeyFor(name));
            Assert.True(AssistantMemoryService.IsDataTool(name), name);
            Assert.True(AssistantAnswerActionPlanner.IsDataTool(name), name);
        }
    }

    // ──────────── 验收 2：质量概览 ────────────

    [Fact]
    public void QueryQualityOverview_ReportsInspectionAndNcrSummary_WithCaveat()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolQualityOverview, Period3Days, Now, null);

        Assert.Contains("检验", result, StringComparison.Ordinal);
        Assert.Contains("NCR", result, StringComparison.Ordinal);
        Assert.Contains("范围：", result, StringComparison.Ordinal);
        // 统计相关不等于故障原因的口径提醒必须出现。
        Assert.Contains(AssistantQualityVocabulary.CaveatCorrelation, result, StringComparison.Ordinal);
    }

    // ──────────── 验收 3：检验记录与不合格品报告 ────────────

    [Fact]
    public void QueryInspections_FiltersByKeyword_AndFlagsSmallSample()
    {
        var service = NewService(FixtureData.Create());

        var all = service.Execute(
            AssistantQualityVocabulary.ToolQueryInspections, Period3Days, Now, null);
        Assert.Contains("QI-20261221-001", all, StringComparison.Ordinal);
        Assert.Contains("QI-20261223-002", all, StringComparison.Ordinal);

        var filtered = service.Execute(
            AssistantQualityVocabulary.ToolQueryInspections,
            "{\"period\":\"最近3天\",\"keyword\":\"QI-20261221-001\"}", Now, null);
        Assert.Contains("QI-20261221-001", filtered, StringComparison.Ordinal);
        Assert.DoesNotContain("QI-20261223-002", filtered, StringComparison.Ordinal);

        // 检验单数低于阈值时必须提示样本不足。
        Assert.Contains(
            AssistantQualityVocabulary.FormatResult(AssistantQualityVocabulary.SampleTooSmall,
                1, QualityStats.MinInspectionSamples),
            filtered, StringComparison.Ordinal);
    }

    [Fact]
    public void QueryNcr_ReturnsDefectQtyDispositionAndRootCause()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolQueryNcr, Period3Days, Now, null);

        Assert.Contains("NCR-20261221-001", result, StringComparison.Ordinal);
        Assert.Contains("划伤", result, StringComparison.Ordinal);
        Assert.Contains("返工", result, StringComparison.Ordinal);

        var filtered = service.Execute(
            AssistantQualityVocabulary.ToolQueryNcr,
            "{\"period\":\"最近3天\",\"defect\":\"划伤\"}", Now, null);
        Assert.Contains("划伤", filtered, StringComparison.Ordinal);
        Assert.DoesNotContain("装配不良", filtered, StringComparison.Ordinal);
    }

    // ──────────── 验收 4：缺陷帕累托 ────────────

    [Fact]
    public void AnalyzeDefectPareto_RanksDefects_WithAbcClassification()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolDefectPareto, Period3Days, Now, null);

        // 划伤 16 件（累计 69.6%）→ A 类；尺寸超差 4 件（累计 87.0%）→ B 类；装配不良 3 件 → C 类。
        Assert.Contains("划伤", result, StringComparison.Ordinal);
        Assert.Contains("A 类", result, StringComparison.Ordinal);
        Assert.Contains("B 类", result, StringComparison.Ordinal);
        Assert.Contains("C 类", result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.ParetoWindowNote, result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.CaveatCorrelation, result, StringComparison.Ordinal);
    }

    // ──────────── 验收 5：良率趋势（前后段对比 + 显著性） ────────────

    [Fact]
    public void AnalyzeQualityTrend_ShowsDailyRates_AndSignificantRise()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolQualityTrend, Period3Days, Now, null);

        Assert.Contains("12-21", result, StringComparison.Ordinal);
        Assert.Contains("12-22", result, StringComparison.Ordinal);
        Assert.Contains("12-23", result, StringComparison.Ordinal);
        // 前半段 1.1% → 后半段 2.7%，样本充足且达统计显著。
        Assert.Contains(AssistantQualityVocabulary.SignificantYes, result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.CaveatCorrelation, result, StringComparison.Ordinal);
    }

    [Fact]
    public void AnalyzeQualityTrend_ReportsSmallSample_WhenPiecesAreFew()
    {
        var service = NewService(CreateTinyData());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolQualityTrend, Period3Days, Now, null);

        Assert.Contains(
            AssistantQualityVocabulary.FormatResult(AssistantQualityVocabulary.SampleTooSmall,
                11, QualityStats.MinRateSamplePieces),
            result, StringComparison.Ordinal);
    }

    // ──────────── 验收 6：SPC 异常解释 ────────────

    [Fact]
    public void AnalyzeSpc_ListsAnalyzableCombinations_WhenDeviceOrItemNotSpecified()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolAnalyzeSpc, Period3Days, Now, null);

        Assert.Contains("孔径", result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.SpcSpecify, result, StringComparison.Ordinal);
    }

    [Fact]
    public void AnalyzeSpc_BuildsControlChart_WithOutOfSpecCount()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolAnalyzeSpc,
            "{\"period\":\"最近3天\",\"device\":\"设备A\",\"item\":\"孔径\"}", Now, null);

        Assert.Contains("SPC I-MR 控制图", result, StringComparison.Ordinal);
        Assert.Contains("超规格", result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.CaveatCorrelation, result, StringComparison.Ordinal);
    }

    // ──────────── 验收 7：过程能力 Cpk ────────────

    [Fact]
    public void AnalyzeCpk_ReportsCapabilityLevel_AndOutOfSpecCount()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolAnalyzeCpk,
            "{\"period\":\"最近3天\",\"device\":\"设备A\",\"item\":\"孔径\"}", Now, null);

        Assert.Contains("过程能力", result, StringComparison.Ordinal);
        Assert.Contains("Cpk", result, StringComparison.Ordinal);
        Assert.Contains("能力不足", result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.CaveatCorrelation, result, StringComparison.Ordinal);
    }

    // ──────────── 验收 8：配方 / 班次质量对比 ────────────

    [Fact]
    public void CompareRecipeQuality_ComparesByDeviceRecipe_AndFlagsSignificantGroup()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolCompareRecipe, Period3Days, Now, null);

        Assert.Contains(AssistantQualityVocabulary.RecipeSection, result, StringComparison.Ordinal);
        Assert.Contains("配方A", result, StringComparison.Ordinal);
        Assert.Contains("配方B", result, StringComparison.Ordinal);
        // 配方口径提醒必须出现（系统未保存历史配方）。
        Assert.Contains(AssistantQualityVocabulary.CaveatRecipeHistory, result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.CaveatCorrelation, result, StringComparison.Ordinal);
    }

    [Fact]
    public void CompareShiftQuality_ComparesByShift_WithDefectBreakdown()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolCompareShift, Period3Days, Now, null);

        Assert.Contains(AssistantQualityVocabulary.ShiftSection, result, StringComparison.Ordinal);
        Assert.Contains("白班", result, StringComparison.Ordinal);
        Assert.Contains("夜班", result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.CaveatCorrelation, result, StringComparison.Ordinal);
    }

    // ──────────── 验收 9：不良批次追溯 ────────────

    [Fact]
    public void TraceDefectBatch_ReturnsTimeline_AndSeparatesCorrelationFromCausation()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolTraceBatch,
            "{\"period\":\"最近3天\",\"batch\":\"B-2026-001\"}", Now, null);

        Assert.Contains("NCR-20261221-001", result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.TraceTimelineNote, result, StringComparison.Ordinal);
    }

    [Fact]
    public void TraceDefectBatch_RequiresAtLeastOneKey()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolTraceBatch, Period3Days, Now, null);

        Assert.Contains(AssistantQualityVocabulary.TraceNeedKey, result, StringComparison.Ordinal);
    }

    [Fact]
    public void TraceDefectBatch_ExactBatchMatch_IsolatesB01FromB010AndB02()
    {
        var data = FixtureData.Create();
        var t = new DateTime(2026, 12, 22, 10, 0, 0);
        data.Record = data.Record with
        {
            Inspections =
            [
                new QualityInspectionDto
                {
                    Id = 1, InspectionNo = "QI-B01", DeviceId = "dA", DeviceName = "设备A",
                    WorkOrderId = 11, ProductCode = "P-01", BatchNo = "B01", Sn = "SN-B01",
                    SampleSize = 5, Result = QualityInspectionResult.Fail, CreatedAt = t,
                },
                new QualityInspectionDto
                {
                    Id = 2, InspectionNo = "QI-B010", DeviceId = "dA", DeviceName = "设备A",
                    WorkOrderId = 12, ProductCode = "P-01", BatchNo = "B010", Sn = "SN-B010",
                    SampleSize = 5, Result = QualityInspectionResult.Fail, CreatedAt = t.AddMinutes(5),
                },
                new QualityInspectionDto
                {
                    Id = 3, InspectionNo = "QI-B02", DeviceId = "dB", DeviceName = "设备B",
                    WorkOrderId = 13, ProductCode = "P-02", BatchNo = "B02", Sn = "SN-B02",
                    SampleSize = 5, Result = QualityInspectionResult.Fail, CreatedAt = t.AddMinutes(10),
                },
            ],
            Nonconformances =
            [
                new NonconformanceDto
                {
                    Id = 1, NcrNo = "NCR-B01", DeviceId = "dA", DeviceName = "设备A",
                    BatchNo = "B01", ProductCode = "P-01", Sn = "SN-B01", DefectName = "划痕", Qty = 1, CreatedAt = t.AddMinutes(1),
                },
                new NonconformanceDto
                {
                    Id = 2, NcrNo = "NCR-B010", DeviceId = "dA", DeviceName = "设备A",
                    BatchNo = "B010", ProductCode = "P-01", Sn = "SN-B010", DefectName = "划痕", Qty = 1, CreatedAt = t.AddMinutes(6),
                },
                new NonconformanceDto
                {
                    Id = 3, NcrNo = "NCR-B02", DeviceId = "dB", DeviceName = "设备B",
                    BatchNo = "B02", ProductCode = "P-02", Sn = "SN-B02", DefectName = "破损", Qty = 1, CreatedAt = t.AddMinutes(11),
                },
            ],
            SnEvents =
            [
                new SnEventRecord { Id = 1, Sn = "SN-B01", BatchNo = "B01", DeviceId = "dA", DeviceName = "设备A", Result = 1, Timestamp = t.AddMinutes(2) },
                new SnEventRecord { Id = 2, Sn = "SN-B010", BatchNo = "B010", DeviceId = "dA", DeviceName = "设备A", Result = 1, Timestamp = t.AddMinutes(7) },
                new SnEventRecord { Id = 3, Sn = "SN-B02", BatchNo = "B02", DeviceId = "dB", DeviceName = "设备B", Result = 1, Timestamp = t.AddMinutes(12) },
            ],
            WorkOrders =
            [
                new WorkOrder { Id = 11, OrderNo = "WO-B01", DeviceId = "dA", DeviceName = "设备A", ProductCode = "P-01", Status = Kanban.Collector.Core.Entities.WorkOrderStatus.Running, CreatedAt = t.AddHours(-1) },
                new WorkOrder { Id = 12, OrderNo = "WO-B010", DeviceId = "dA", DeviceName = "设备A", ProductCode = "P-01", Status = Kanban.Collector.Core.Entities.WorkOrderStatus.Running, CreatedAt = t.AddHours(-1) },
                new WorkOrder { Id = 99, OrderNo = "WO-OTHER", DeviceId = "dB", DeviceName = "设备B", ProductCode = "P-99", Status = Kanban.Collector.Core.Entities.WorkOrderStatus.Running, CreatedAt = t.AddHours(-1) },
            ],
        };

        var service = NewService(data);
        var result = service.Execute(
            AssistantQualityVocabulary.ToolTraceBatch,
            "{\"period\":\"最近3天\",\"batch\":\"B01\",\"max_rows\":30}", Now, null);

        Assert.Contains("QI-B01", result, StringComparison.Ordinal);
        Assert.Contains("NCR-B01", result, StringComparison.Ordinal);
        Assert.Contains("SN-B01", result, StringComparison.Ordinal);
        Assert.Contains("WO-B01", result, StringComparison.Ordinal);

        Assert.DoesNotContain("B010", result, StringComparison.Ordinal);
        Assert.DoesNotContain("B02", result, StringComparison.Ordinal);
        Assert.DoesNotContain("WO-OTHER", result, StringComparison.Ordinal);
    }

    [Fact]
    public void TraceDefectBatch_LinksSnAndWorkOrderViaInspection_AndHintsMissingBatchKey()
    {
        var data = FixtureData.Create();
        var t = new DateTime(2026, 12, 22, 10, 0, 0);
        data.Record = data.Record with
        {
            Inspections =
            [
                new QualityInspectionDto
                {
                    Id = 1, InspectionNo = "QI-101", DeviceId = "dA", DeviceName = "设备A",
                    WorkOrderId = 101, ProductCode = "P-01", BatchNo = "B01", Sn = "SN-LINKED",
                    SampleSize = 3, Result = QualityInspectionResult.Fail, CreatedAt = t,
                },
            ],
            Nonconformances = [],
            SnEvents =
            [
                new SnEventRecord { Id = 1, Sn = "SN-LINKED", BatchNo = null, WorkOrderId = 101, DeviceId = "dA", DeviceName = "设备A", Result = 1, Timestamp = t.AddMinutes(1) },
                new SnEventRecord { Id = 2, Sn = "SN-UNRELATED", BatchNo = null, WorkOrderId = 999, DeviceId = "dA", DeviceName = "设备A", Result = 0, Timestamp = t.AddMinutes(2) },
            ],
            WorkOrders =
            [
                new WorkOrder { Id = 101, OrderNo = "WO-101", DeviceId = "dA", DeviceName = "设备A", ProductCode = "P-01", Status = Kanban.Collector.Core.Entities.WorkOrderStatus.Running, CreatedAt = t.AddHours(-1) },
            ],
        };

        var service = NewService(data);
        var result = service.Execute(
            AssistantQualityVocabulary.ToolTraceBatch,
            "{\"period\":\"最近3天\",\"batch\":\"B01\",\"max_rows\":20}", Now, null);

        Assert.Contains("SN-LINKED", result, StringComparison.Ordinal);
        Assert.Contains("WO-101", result, StringComparison.Ordinal);
        Assert.DoesNotContain("SN-UNRELATED", result, StringComparison.Ordinal);
        Assert.Contains("提示：", result, StringComparison.Ordinal);
    }

    [Fact]
    public void TraceDefectBatch_DistinguishesDirectAndTimeRelatedAlarms()
    {
        var data = FixtureData.Create();
        var t = new DateTime(2026, 12, 22, 10, 0, 0);
        data.Record = data.Record with
        {
            Inspections =
            [
                new QualityInspectionDto
                {
                    Id = 1, InspectionNo = "QI-01", DeviceId = "dA", DeviceName = "设备A",
                    ProductCode = "P-01", BatchNo = "B01", Sn = "SN-01",
                    SampleSize = 1, Result = QualityInspectionResult.Fail, CreatedAt = t,
                },
            ],
            Nonconformances = [],
            SnEvents = [],
            WorkOrders = [],
            AlarmEvents =
            [
                new AlarmEventRecord { DeviceId = "dA", DeviceName = "设备A", AlarmName = "直接报警", EventType = Kanban.Collector.Core.Entities.AlarmEventType.Triggered, EventTime = t.AddMinutes(10) },
                new AlarmEventRecord { DeviceId = "dA", DeviceName = "设备A", AlarmName = "远时报警", EventType = Kanban.Collector.Core.Entities.AlarmEventType.Triggered, EventTime = t.AddHours(4) },
                new AlarmEventRecord { DeviceId = "dB", DeviceName = "设备B", AlarmName = "无关设备报警", EventType = Kanban.Collector.Core.Entities.AlarmEventType.Triggered, EventTime = t.AddMinutes(5) },
            ],
        };

        var service = NewService(data);
        var result = service.Execute(
            AssistantQualityVocabulary.ToolTraceBatch,
            "{\"period\":\"最近3天\",\"batch\":\"B01\",\"max_rows\":20}", Now, null);

        Assert.Contains("直接关联报警", result, StringComparison.Ordinal);
        Assert.Contains("直接报警", result, StringComparison.Ordinal);
        Assert.Contains("时间相关报警", result, StringComparison.Ordinal);
        Assert.Contains("远时报警", result, StringComparison.Ordinal);
        Assert.DoesNotContain("无关设备报警", result, StringComparison.Ordinal);
    }

    // ──────────── 验收 10：不良率升高综合排查（8 步） ────────────

    [Fact]
    public void DiagnoseDefectRateRise_RunsAllEightSteps_AndKeepsHypothesesAsHypotheses()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolDiagnoseRise, Period3Days, Now, null);

        Assert.Contains(
            AssistantQualityVocabulary.FormatResult(AssistantQualityVocabulary.DiagnosisStep1, 3),
            result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.DiagnosisStep2, result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.DiagnosisStep3, result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.DiagnosisStep4, result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.DiagnosisStep5, result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.DiagnosisStep6, result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.DiagnosisStep7, result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.DiagnosisStep8, result, StringComparison.Ordinal);

        // 口径必须写明分母与置信区间。
        Assert.Contains("95% 区间", result, StringComparison.Ordinal);
        // 报警前后对比在无报警数据时必须明说，而不是留白。
        Assert.Contains(AssistantQualityVocabulary.AlarmContrastNone, result, StringComparison.Ordinal);
        // 历史质量问题检索。
        Assert.Contains("历史质量问题", result, StringComparison.Ordinal);
        // 待验证清单与「不是已确认根因」的提示。
        Assert.Contains(AssistantQualityVocabulary.HypothesisVerifyAction, result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.CaveatCausal, result, StringComparison.Ordinal);
    }

    [Fact]
    public void DiagnoseDefectRateRise_ListsDeviceConcentrationHypothesis_WithVerificationAction()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolDiagnoseRise, Period3Days, Now, null);

        // 设备A 不良率显著高于其余设备 → 给出假设 + 验证动作。
        Assert.Contains(AssistantQualityVocabulary.HypothesisTitleDevice, result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.VerifyDevice, result, StringComparison.Ordinal);
    }

    [Fact]
    public void DiagnoseDefectRateRise_ComparesQualityAroundAlarmEvents()
    {
        var data = FixtureData.Create();
        data.Record = data.Record with { AlarmEvents = FixtureData.BuildAlarms() };
        var service = NewService(data);

        var result = service.Execute(
            AssistantQualityVocabulary.ToolDiagnoseRise, Period3Days, Now, null);

        Assert.Contains(
            AssistantQualityVocabulary.FormatResult(AssistantQualityVocabulary.AlarmContrastTitle, 30),
            result, StringComparison.Ordinal);
        Assert.Contains("压铸机超温", result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.AlarmContrastNote, result, StringComparison.Ordinal);
    }

    [Fact]
    public void DiagnoseDefectRateRise_FallsBackToRandomFluctuation_WhenSampleTooSmall()
    {
        // 产线样本只有 11 件：后半段没有产量，前后段无法比较，必须显式说明样本不足。
        var service = NewService(CreateTinyData());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolDiagnoseRise, Period3Days, Now, null);

        Assert.Contains(AssistantQualityVocabulary.HypothesisTitleRandom, result, StringComparison.Ordinal);
        Assert.Contains(AssistantQualityVocabulary.VerifyRandom, result, StringComparison.Ordinal);
        // 分母与置信区间必须写明，避免把百分比当成定论。
        Assert.Contains("95% 区间", result, StringComparison.Ordinal);
    }

    // ──────────── 验收 11：未知工具与无效参数不静默 ────────────

    [Fact]
    public void Execute_RejectsUnknownTool_AndInvalidPeriod()
    {
        var service = NewService(FixtureData.Create());

        Assert.Equal(
            AssistantQualityVocabulary.UnknownTool,
            service.Execute("query_unknown_quality", "{}", Now, null));

        var invalid = service.Execute(
            AssistantQualityVocabulary.ToolQualityTrend, "{\"period\":\"任意时间\"}", Now, null);
        Assert.Contains("无法识别时间条件", invalid, StringComparison.Ordinal);
        // 非法时间不得静默回退到默认区间。
        Assert.DoesNotContain("至", invalid.Split('\n')[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Execute_ReportsUnknownDevice_InsteadOfEmptyResult()
    {
        var service = NewService(FixtureData.Create());

        var result = service.Execute(
            AssistantQualityVocabulary.ToolQualityOverview,
            "{\"period\":\"最近3天\",\"device\":\"不存在的设备\"}", Now, null);

        Assert.Contains("没有名为", result, StringComparison.Ordinal);
    }

    // ──────────── 验收 12：Broker 派发、权限与缓存 ────────────

    [Fact]
    public void Broker_DispatchesQualityTools_AndCachesResults()
    {
        var data = FixtureData.Create();
        var cache = new AssistantQueryCache();
        var broker = new AssistantToolBroker(
            null!, null!, new RoleAuth(UserRole.Operator),
            cache: cache,
            qualityAnalysis: NewService(data));

        var first = broker.Execute(
            AssistantQualityVocabulary.ToolQualityTrend, Period3Days, Now, null, "最近不良率怎么样", CancellationToken.None);
        Assert.Contains("12-21", first, StringComparison.Ordinal);
        Assert.Equal(1, cache.Count);
        Assert.Equal(1, cache.Misses);

        var second = broker.Execute(
            AssistantQualityVocabulary.ToolQualityTrend, Period3Days, Now, null, "最近不良率怎么样", CancellationToken.None);
        Assert.Equal(first, second);
        Assert.Equal(1, cache.Hits);
    }

    [Fact]
    public void Broker_RejectsQualityTool_WhenServiceIsNotConfigured()
    {
        var broker = new AssistantToolBroker(null!, null!, new RoleAuth(UserRole.Operator));

        var result = broker.Execute(
            AssistantQualityVocabulary.ToolQualityOverview, Period3Days, Now, null, "质量概览", CancellationToken.None);

        Assert.Equal(AssistantQualityVocabulary.ServiceUnavailable, result);
    }

    [Fact]
    public void Broker_AllowsQualityToolsForOperatorRole()
    {
        var broker = new AssistantToolBroker(
            null!, null!, new RoleAuth(UserRole.Operator),
            qualityAnalysis: NewService(FixtureData.Create()));

        var result = broker.Execute(
            AssistantQualityVocabulary.ToolDefectPareto, Period3Days, Now, null, "缺陷帕累托", CancellationToken.None);

        Assert.Contains("划伤", result, StringComparison.Ordinal);
    }

    // ──────────── 测试替身 ────────────

    private sealed class RoleAuth : IAuthorizationService
    {
        public RoleAuth(UserRole role) => Role = role;

        public UserRole Role { get; }

        public bool IsInRole(UserRole required) => Role.AtLeast(required);

        public bool CanManageDevices => Role.IsEngineerOrAbove();

        public bool CanManageSystem => Role.IsAdmin();

        public event EventHandler? AuthorizationChanged
        {
            add { }
            remove { }
        }
    }

    [Fact]
    public void QueryInspections_ReportsDataCoverageSummary_WhenExceeding200()
    {
        var data = FixtureData.Create();
        var t = new DateTime(2026, 12, 22, 10, 0, 0);
        var inspections = Enumerable.Range(1, 450)
            .Select(i => new QualityInspectionDto
            {
                Id = i,
                InspectionNo = $"QI-{i:0000}",
                DeviceId = "dA",
                DeviceName = "设备A",
                ProductCode = "P-01",
                BatchNo = i <= 120 ? "B01" : "B02",
                SampleSize = 5,
                Result = QualityInspectionResult.Pass,
                CreatedAt = t.AddMinutes(i),
            })
            .ToList();
        data.Record = data.Record with
        {
            Inspections = inspections,
            Coverage = new QualityDataCoverage(450, 450, 0, 0, 0, 0),
        };

        var service = NewService(data);
        var result = service.Execute(
            AssistantQualityVocabulary.ToolQueryInspections,
            "{\"period\":\"最近3天\",\"batch\":\"B01\",\"limit\":\"20\"}", Now, null);

        Assert.Contains("数据库共 450 条", result, StringComparison.Ordinal);
        Assert.Contains("实际读取 450 条", result, StringComparison.Ordinal);
        Assert.Contains("覆盖率 100%", result, StringComparison.Ordinal);
        Assert.Contains("条件匹配 120 条", result, StringComparison.Ordinal);
        Assert.Contains("页面展示 20 条", result, StringComparison.Ordinal);
    }

    private sealed class FakeQualityData : IQualityAnalysisData
    {
        public QualityRecordSet Record { get; set; } = new([], [], [], [], [], [], [], [], null, []);

        public IReadOnlyList<NonconformanceDto> HistoricalNcrs { get; set; } = [];

        public QualityRecordSet Load(QualityAnalysisOptions options, DateTime now)
        {
            var deviceIds = Record.Devices
                .Where(device => options.DeviceName is null
                                 || string.Equals(device.Name?.Trim(), options.DeviceName, StringComparison.Ordinal))
                .Select(device => device.Id)
                .ToHashSet(StringComparer.Ordinal);
            bool InScope(string deviceId) => deviceIds.Count == 0 || deviceIds.Contains(deviceId);

            return Record with
            {
                ProductionLogs = Record.ProductionLogs.Where(log => InScope(log.DeviceId)).ToList(),
                AlarmEvents = Record.AlarmEvents.Where(alarm => InScope(alarm.DeviceId)).ToList(),
                Inspections = Record.Inspections.Where(item => InScope(item.DeviceId)).ToList(),
                Nonconformances = Record.Nonconformances.Where(item => InScope(item.DeviceId)).ToList(),
                WorkOrders = Record.WorkOrders.Where(order => InScope(order.DeviceId)).ToList(),
                SnEvents = Record.SnEvents.Where(item => InScope(item.DeviceId)).ToList(),
            };
        }

        public IReadOnlyList<NonconformanceDto> LoadHistoricalNcrs(string? keyword, string? deviceId, int limit)
            => HistoricalNcrs
                .Where(item => keyword is null
                               || item.DefectName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                .Where(item => deviceId is null || string.Equals(item.DeviceId, deviceId, StringComparison.Ordinal))
                .Take(Math.Max(1, limit))
                .ToList();
    }

    /// <summary>
    /// 固定数据集：2 台设备 × 2 班次 × 3 天，设备A 不良率逐日上升（2→13→26），
    /// 设备B 稳定（4→5→6），白班差于夜班；用于趋势、分层对比与综合排查。
    /// </summary>
    private static class FixtureData
    {
        private static readonly DateTime[] Days =
        [
            new(2026, 12, 21),
            new(2026, 12, 22),
            new(2026, 12, 23),
        ];

        /// <summary>
        /// 白班 08:00-12:00、夜班 16:00-20:00：同一设备的两个班次时间必须不重叠，
        /// 否则累计值会在同一时间轴上交错，班次实例切分会把每行都拆成独立实例（差分恒为 0）。
        /// </summary>
        private static readonly (int StartHour, int Hours)[] ShiftWindows = [(8, 5), (16, 5)];

        private static readonly string[] ShiftNames = ["白班", "夜班"];

        /// <summary>每台设备、每个班次、每天的逐小时 NG 增量（累加即当日不良件数）。</summary>
        private static readonly (string DeviceId, string DeviceName, int ShiftIndex, int[][] NgByDay)[] ShiftSeries =
        {
            ("dA", "设备A", 0, [new[] { 1, 1, 0, 0, 0 }, new[] { 3, 3, 3, 2, 2 }, new[] { 4, 4, 4, 6, 42 }]),
            ("dA", "设备A", 1, [new[] { 1, 1, 1, 0, 0 }, new[] { 1, 1, 1, 1, 0 }, new[] { 1, 1, 1, 1, 1 }]),
            ("dB", "设备B", 0, [new[] { 1, 1, 1, 1, 0 }, new[] { 1, 1, 1, 1, 1 }, new[] { 2, 1, 1, 1, 1 }]),
            ("dB", "设备B", 1, [new[] { 1, 1, 1, 1, 1 }, new[] { 2, 1, 1, 1, 1 }, new[] { 2, 2, 1, 1, 1 }]),
        };

        /// <summary>每班次每小时产出（件）。</summary>
        private const int OkPerHour = 100;

        public static FakeQualityData Create()
        {
            var devices = new List<Device>
            {
                new() { Id = "dA", Name = "设备A", RecipeName = "配方A" },
                new() { Id = "dB", Name = "设备B", RecipeName = "配方B" },
            };

            var logs = new List<ProductionLog>();
            foreach (var (deviceId, deviceName, shiftIndex, ngByDay) in ShiftSeries)
            {
                var (startHour, hours) = ShiftWindows[shiftIndex];
                var shiftName = ShiftNames[shiftIndex];
                for (var dayIndex = 0; dayIndex < Days.Length; dayIndex++)
                {
                    var day = Days[dayIndex];
                    var ok = 0;
                    var ng = 0;
                    var perHour = ngByDay[dayIndex];
                    for (var hour = 0; hour < hours; hour++)
                    {
                        ok += OkPerHour;
                        ng += perHour[hour];
                        logs.Add(new ProductionLog
                        {
                            DeviceId = deviceId,
                            DeviceName = deviceName,
                            ShiftName = shiftName,
                            OkProduction = ok,
                            NgProduction = ng,
                            Timestamp = day.AddHours(startHour + hour),
                        });
                    }
                }
            }

            var inspections = new List<QualityInspectionDto>();
            for (var index = 0; index < 8; index++)
            {
                var day = Days[index % Days.Length];
                var deviceId = index % 2 == 0 ? "dA" : "dB";
                var deviceName = index % 2 == 0 ? "设备A" : "设备B";
                var failed = index % 4 == 0;
                inspections.Add(new QualityInspectionDto
                {
                    Id = index + 1,
                    InspectionNo = $"QI-2026{day.Month:00}{day.Day:00}-{(index / Days.Length) + 1:000}",
                    DeviceId = deviceId,
                    DeviceName = deviceName,
                    ProductCode = index % 2 == 0 ? "P-1001" : "P-1002",
                    BatchNo = index < 4 ? "B-2026-001" : "B-2026-002",
                    Sn = $"SN2026{index:0000}",
                    SampleSize = 32,
                    Status = index % 3 == 0 ? QualityInspectionStatus.Open : QualityInspectionStatus.Closed,
                    Result = failed ? QualityInspectionResult.Fail : QualityInspectionResult.Pass,
                    Inspector = "质检员",
                    CreatedAt = day.AddHours(9),
                    UpdatedAt = day.AddHours(10),
                    Items =
                    [
                        new QualityInspectionItemDto
                        {
                            Id = index + 1,
                            ItemName = "孔径",
                            Unit = "mm",
                            Nominal = 11.0,
                            LowerLimit = 10.0,
                            UpperLimit = 12.0,
                            Measurements = BuildMeasurements(failed),
                            Result = failed ? QualityInspectionResult.Fail : QualityInspectionResult.Pass,
                        },
                    ],
                });
            }

            var ncrs = new List<NonconformanceDto>
            {
                NewNcr(1, "NCR-20261221-001", "划伤", 8, "B-2026-001", "P-1001", "dA", "设备A",
                    NonconformanceSeverity.Major, NonconformanceDisposition.Rework, new DateTime(2026, 12, 21, 10, 0, 0),
                    "来料毛刺超标", "增加来料全检"),
                NewNcr(2, "NCR-20261221-002", "装配不良", 2, "B-2026-001", "P-1002", "dB", "设备B",
                    NonconformanceSeverity.Minor, NonconformanceDisposition.Scrap, new DateTime(2026, 12, 21, 15, 0, 0),
                    "治具磨损", "更换治具"),
                NewNcr(3, "NCR-20261222-001", "尺寸超差", 5, "B-2026-002", "P-1001", "dA", "设备A",
                    NonconformanceSeverity.Critical, NonconformanceDisposition.Pending, new DateTime(2026, 12, 22, 11, 0, 0),
                    "模具热变形", "模具保养"),
                NewNcr(4, "NCR-20261222-002", "划伤", 4, "B-2026-002", "P-1001", "dA", "设备A",
                    NonconformanceSeverity.Major, NonconformanceDisposition.Rework, new DateTime(2026, 12, 22, 16, 0, 0),
                    "夹爪松动", "重新标定夹爪"),
                NewNcr(5, "NCR-20261223-001", "划伤", 9, "B-2026-002", "P-1001", "dA", "设备A",
                    NonconformanceSeverity.Critical, NonconformanceDisposition.Scrap, new DateTime(2026, 12, 23, 9, 0, 0),
                    "压铸温度异常", "复核压铸参数"),
                NewNcr(6, "NCR-20261223-002", "装配不良", 3, "B-2026-002", "P-1002", "dB", "设备B",
                    NonconformanceSeverity.Minor, NonconformanceDisposition.Concession, new DateTime(2026, 12, 23, 14, 0, 0),
                    "人工装配偏移", "增加自检"),
            };

            var orders = new List<WorkOrder>
            {
                new()
                {
                    Id = 1, OrderNo = "WO-2026-001", ProductCode = "P-1001", ProductName = "产品一",
                    DeviceId = "dA", DeviceName = "设备A", Status = Kanban.Collector.Core.Entities.WorkOrderStatus.Running,
                    PlannedStart = new DateTime(2026, 12, 21, 8, 0, 0),
                    PlannedEnd = new DateTime(2026, 12, 24, 8, 0, 0),
                },
                new()
                {
                    Id = 2, OrderNo = "WO-2026-002", ProductCode = "P-1002", ProductName = "产品二",
                    DeviceId = "dB", DeviceName = "设备B", Status = Kanban.Collector.Core.Entities.WorkOrderStatus.Running,
                    PlannedStart = new DateTime(2026, 12, 21, 8, 0, 0),
                    PlannedEnd = new DateTime(2026, 12, 24, 8, 0, 0),
                },
            };

            var snEvents = new List<SnEventRecord>
            {
                new()
                {
                    Id = 1, Sn = "SN20260001", DeviceId = "dA", DeviceName = "设备A",
                    ShiftName = "白班", Result = 1, BatchNo = "B-2026-001",
                    Timestamp = new DateTime(2026, 12, 21, 9, 30, 0),
                },
            };

            var data = new FakeQualityData
            {
                Record = new QualityRecordSet(
                    logs,
                    BuildDefectBounds(),
                    [],
                    inspections,
                    ncrs,
                    orders,
                    devices,
                    snEvents,
                    BuildOverview(inspections, ncrs),
                    ["设备A 点检要点：压铸温度每班确认一次"]),
                HistoricalNcrs = ncrs,
            };
            return data;
        }

        /// <summary>报警前后对比数据：设备A 白班 12-23 11:30 报警，之后半小时不良明显上升。</summary>
        public static IReadOnlyList<AlarmEventRecord> BuildAlarms()
        {
            var alarms = new List<AlarmEventRecord>
            {
                new()
                {
                    Id = 1, DeviceId = "dA", DeviceName = "设备A", AlarmId = "A-1001",
                    AlarmName = "压铸机超温", EventType = Kanban.Collector.Core.Entities.AlarmEventType.Triggered,
                    EventTime = new DateTime(2026, 12, 23, 11, 30, 0), ShiftName = "白班",
                },
            };
            return alarms;
        }

        /// <summary>判定不合格的检验项带 2 个超规格测量值，合格项全部在规格内。</summary>
        private static List<double> BuildMeasurements(bool withOutOfSpec)
        {
            var values = new List<double>();
            for (var index = 0; index < 38; index++)
                values.Add(11.0 + ((index % 7) - 3) * 0.08);
            if (withOutOfSpec)
            {
                values.Add(13.0);
                values.Add(13.2);
            }
            return values;
        }

        private static NonconformanceDto NewNcr(
            int id, string no, string defect, int qty, string batch, string product,
            string deviceId, string deviceName, NonconformanceSeverity severity,
            NonconformanceDisposition disposition, DateTime createdAt, string cause, string action)
            => new()
            {
                Id = id,
                NcrNo = no,
                DefectName = defect,
                Qty = qty,
                BatchNo = batch,
                ProductCode = product,
                DeviceId = deviceId,
                DeviceName = deviceName,
                Severity = severity,
                Disposition = disposition,
                Status = NonconformanceStatus.Open,
                RootCause = cause,
                Action = action,
                CreatedAt = createdAt,
                UpdatedAt = createdAt,
            };

        /// <summary>缺陷累计快照：划伤 16、尺寸超差 4、装配不良 3（窗口增量口径）。</summary>
        private static IReadOnlyList<DefectHistoryPoint> BuildDefectBounds()
        {
            var points = new List<DefectHistoryPoint>();
            void Series(string defectId, string defectName, string shift, int first, int last)
            {
                points.Add(new DefectHistoryPoint(defectId, defectName, new DateTime(2026, 12, 21, 8, 0, 0), first, shift));
                points.Add(new DefectHistoryPoint(defectId, defectName, new DateTime(2026, 12, 23, 20, 0, 0), last, shift));
            }

            Series("D1", "划伤", "白班", 10, 26);
            Series("D2", "尺寸超差", "白班", 5, 9);
            Series("D3", "装配不良", "夜班", 3, 6);
            return points;
        }

        private static QualityOverviewDto BuildOverview(
            IReadOnlyList<QualityInspectionDto> inspections, IReadOnlyList<NonconformanceDto> ncrs)
        {
            var passed = inspections.Count(x => x.Result == QualityInspectionResult.Pass);
            var failed = inspections.Count(x => x.Result == QualityInspectionResult.Fail);
            var judged = passed + failed;
            return new QualityOverviewDto
            {
                From = new DateTime(2026, 12, 21, 0, 0, 0),
                To = Now,
                InspectionCount = inspections.Count,
                PassCount = passed,
                FailCount = failed,
                PendingCount = inspections.Count - judged,
                OpenInspectionCount = inspections.Count(x => x.Status == QualityInspectionStatus.Open),
                PassRate = judged > 0 ? (double)passed / judged : 0,
                NonconformanceCount = ncrs.Count,
                OpenNonconformanceCount = ncrs.Count(x => x.Status == NonconformanceStatus.Open),
                NonconformanceQty = ncrs.Sum(x => x.Qty),
                CapabilityTotal = 1,
                DispositionStats = ncrs
                    .GroupBy(x => x.Disposition.ToString())
                    .Select(g => new QualityCountStatDto { Name = g.Key, Count = g.Count() })
                    .ToList(),
                TopDefects = ncrs
                    .GroupBy(x => x.DefectName)
                    .Select(g => new QualityCountStatDto { Name = g.Key, Count = g.Sum(x => x.Qty) })
                    .OrderByDescending(x => x.Count)
                    .ToList(),
            };
        }
    }
}
