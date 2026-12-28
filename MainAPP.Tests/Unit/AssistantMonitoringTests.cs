using System.Diagnostics;
using System.IO;
using System.Windows;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Models;
using MainAPP.Resources;
using MainAPP.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>
/// P0-03 主动异常检测回归测试：覆盖 10 类检测规则、去重与忽略、排除时段、
/// 基线不足提示、大模型断开降级、关闭开关以及后台运行不阻塞调用方。
/// </summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class AssistantMonitoringTests
{
    private static readonly DateTime Now = new(2026, 12, 22, 14, 0, 0);

    // ──────────── 验收：无需打开 AI 窗口 / 60 秒内提醒 / 产量异常 ────────────

    [Fact]
    public async Task ProductionDrop_ProducesAlertWithoutAssistantWindow()
    {
        using var fixture = new Fixture();
        fixture.AddProductionDropHistory();
        fixture.AddProductionDropCurrent(dropTo: 76);
        fixture.EnableOnly(AnomalyRuleKind.ProductionDrop);

        await fixture.Service.RunOnceAsync(Now);

        var evt = Assert.Single(fixture.Raised);
        Assert.Equal(AnomalyRuleKind.ProductionDrop, evt.Rule);
        Assert.Equal("设备03", evt.DeviceName);
        Assert.Equal(Now, evt.DetectedAt);
        Assert.Equal(AnomalySeverity.Medium, evt.Severity);
        Assert.Contains("24.0", evt.Summary);
        Assert.Contains("设备03", evt.ActionQuestion);
        Assert.Equal(76, evt.Metrics[0].Observed);
        Assert.Equal(100, evt.Metrics[0].Baseline);
        Assert.Empty(fixture.Service.GetBaselineNotices());
        Assert.Single(fixture.Service.GetRecentEvents());
    }

    [Fact]
    public void ProductionDrop_IncludesRelatedAlarmEvidence()
    {
        using var fixture = new Fixture();
        fixture.AddProductionDropHistory();
        fixture.AddProductionDropCurrent(dropTo: 76);
        fixture.AddAlarm(Now.AddMinutes(-12), "A1", "夹具到位超时");
        fixture.AddAlarm(Now.AddMinutes(-6), "A1", "夹具到位超时");

        var evaluation = fixture.Engine.Evaluate(fixture.Device, null, Now, Fixture.Only(AnomalyRuleKind.ProductionDrop));

        var evt = Assert.Single(evaluation.Events);
        Assert.Contains(evt.Evidence, item => item.Contains("夹具到位超时") && item.Contains("2"));
    }

    [Fact]
    public void CycleTimeIncrease_DetectsSlowerCycle()
    {
        using var fixture = new Fixture();
        // 历史同期：1800 秒运行产出 146 件 → 约 12.33 秒/件
        for (var offset = 1; offset <= 3; offset++)
        {
            var day = Now.Date.AddDays(-offset);
            fixture.AddWindowProduction(day, 146);
            fixture.AddRunningAt(day.AddHours(13).AddMinutes(30));
        }
        // 当前窗口：1610 秒运行产出 112 件 → 约 14.38 秒/件（+16.6%）
        fixture.AddWindowProduction(Now.Date, 112);
        fixture.AddRunningAt(Now.Date.AddHours(13).AddMinutes(30));
        fixture.AddTransition(Now.AddSeconds(-190), 1, 2);

        var evaluation = fixture.Engine.Evaluate(fixture.Device, null, Now, Fixture.Only(AnomalyRuleKind.CycleTimeIncrease));

        var evt = Assert.Single(evaluation.Events, item => item.Rule == AnomalyRuleKind.CycleTimeIncrease);
        Assert.Equal(AnomalySeverity.Medium, evt.Severity);
        Assert.Contains("节拍", evt.Summary);
        Assert.InRange(evt.Metrics[0].Observed, 14.3, 14.5);
        Assert.InRange(evt.Metrics[0].Baseline ?? 0, 12.2, 12.4);
    }

    [Fact]
    public void OeeDrop_DetectsSameShiftDrop()
    {
        using var fixture = new Fixture();
        for (var offset = 1; offset <= 3; offset++)
        {
            var day = Now.Date.AddDays(-offset);
            fixture.AddShiftProduction(day, 3400);
            fixture.AddRunningAt(day.AddHours(8));
        }
        fixture.AddShiftProduction(Now.Date, 1000, end: Now);
        fixture.AddRunningAt(Now.Date.AddHours(8));

        var evaluation = fixture.Engine.Evaluate(fixture.Device, null, Now, Fixture.Only(AnomalyRuleKind.OeeDrop));

        var evt = Assert.Single(evaluation.Events, item => item.Rule == AnomalyRuleKind.OeeDrop);
        Assert.Equal(AnomalySeverity.Critical, evt.Severity);
        Assert.Contains("OEE", evt.Summary);
        Assert.InRange(evt.Metrics[0].Observed, 55.0, 56.0);
        Assert.InRange(evt.Metrics[0].Baseline ?? 0, 94.0, 95.0);
    }

    [Fact]
    public void AlarmFrequency_DetectsRepeatedAlarmInSlidingWindow()
    {
        using var fixture = new Fixture();
        for (var i = 0; i < 5; i++)
            fixture.AddAlarm(Now.AddMinutes(-9 + i), "A1", "夹具到位超时");
        for (var i = 0; i < 2; i++)
            fixture.AddAlarm(Now.AddMinutes(-8 + i), "A2", "扫码失败");

        var evaluation = fixture.Engine.Evaluate(fixture.Device, null, Now, Fixture.Only(AnomalyRuleKind.AlarmFrequency));

        var evt = Assert.Single(evaluation.Events);
        Assert.Equal(AnomalyRuleKind.AlarmFrequency, evt.Rule);
        Assert.Equal("alarm|A1", evt.Signature);
        Assert.Contains("5", evt.Summary);
        Assert.Contains("夹具到位超时", evt.Summary);
    }

    [Fact]
    public void LongDowntime_DetectsDowntimeOverTenMinutes_AndIgnoresShorter()
    {
        using var fixture = new Fixture();
        fixture.AddRunningAt(Now.AddHours(-1));
        fixture.AddTransition(Now.AddMinutes(-15), 1, 2);

        var evaluation = fixture.Engine.Evaluate(fixture.Device, null, Now, Fixture.Only(AnomalyRuleKind.LongDowntime));

        var evt = Assert.Single(evaluation.Events);
        Assert.Equal(AnomalyRuleKind.LongDowntime, evt.Rule);
        Assert.Contains("报警", evt.Summary);
        Assert.InRange(evt.Metrics[0].Observed, 14.9, 15.1);

        using var shortFixture = new Fixture();
        shortFixture.AddRunningAt(Now.AddHours(-1));
        shortFixture.AddTransition(Now.AddMinutes(-5), 1, 2);
        var shortEvaluation = shortFixture.Engine.Evaluate(shortFixture.Device, null, Now, Fixture.Only(AnomalyRuleKind.LongDowntime));
        Assert.Empty(shortEvaluation.Events);
    }

    [Fact]
    public void MicroStops_DetectsFrequentShortStopsAgainstBaseline()
    {
        using var fixture = new Fixture();
        for (var offset = 1; offset <= 3; offset++)
        {
            var day = Now.Date.AddDays(-offset);
            fixture.AddRunningAt(day.AddHours(13).AddMinutes(29));
            fixture.AddTransition(day.AddHours(13).AddMinutes(31), 1, 2);
            fixture.AddTransition(day.AddHours(13).AddMinutes(31).AddSeconds(30), 2, 1);
        }
        fixture.AddRunningAt(Now.Date.AddHours(13).AddMinutes(29));
        for (var i = 0; i < 4; i++)
        {
            var start = Now.Date.AddHours(13).AddMinutes(31 + i * 2);
            fixture.AddTransition(start, 1, 2);
            fixture.AddTransition(start.AddSeconds(30), 2, 1);
        }

        var evaluation = fixture.Engine.Evaluate(fixture.Device, null, Now, Fixture.Only(AnomalyRuleKind.MicroStops));

        var evt = Assert.Single(evaluation.Events, item => item.Rule == AnomalyRuleKind.MicroStops);
        Assert.Equal(4, evt.Metrics[0].Observed);
        Assert.Equal(1, evt.Metrics[0].Baseline);
        Assert.Contains("微停机", evt.Summary);
    }

    [Fact]
    public void YieldDrop_DetectsDropAndRequiresSampleSize()
    {
        using var fixture = new Fixture();
        for (var offset = 1; offset <= 3; offset++)
        {
            var day = Now.Date.AddDays(-offset);
            fixture.AddShiftProduction(day, 980, 20);
            fixture.AddRunningAt(day.AddHours(8));
        }
        fixture.AddShiftProduction(Now.Date, 940, 60, end: Now);
        fixture.AddRunningAt(Now.Date.AddHours(8));

        var evaluation = fixture.Engine.Evaluate(fixture.Device, null, Now, Fixture.Only(AnomalyRuleKind.YieldDrop));

        var evt = Assert.Single(evaluation.Events, item => item.Rule == AnomalyRuleKind.YieldDrop);
        Assert.Contains("良率", evt.Summary);
        Assert.InRange(evt.Metrics[0].Observed, 93.9, 94.1);
        Assert.InRange(evt.Metrics[0].Baseline ?? 0, 97.9, 98.1);

        using var smallSampleFixture = new Fixture();
        for (var offset = 1; offset <= 3; offset++)
        {
            var day = Now.Date.AddDays(-offset);
            smallSampleFixture.AddShiftProduction(day, 980, 20);
            smallSampleFixture.AddRunningAt(day.AddHours(8));
        }
        // 当前班次只有 20 件样本，低于最小样本量 30，不能仅凭比例判定良率下降
        smallSampleFixture.AddShiftProduction(Now.Date, 18, 2, end: Now);
        smallSampleFixture.AddRunningAt(Now.Date.AddHours(8));
        var smallEvaluation = smallSampleFixture.Engine.Evaluate(smallSampleFixture.Device, null, Now, Fixture.Only(AnomalyRuleKind.YieldDrop));
        Assert.Empty(smallEvaluation.Events);
    }

    [Fact]
    public void WorkOrderBehind_DetectsLaggingProgress()
    {
        using var fixture = new Fixture();
        fixture.WorkOrders.WorkOrders.Add(new WorkOrder
        {
            Id = 1,
            OrderNo = "WO-001",
            ProductName = "壳体",
            DeviceId = fixture.Device.Id,
            DeviceName = fixture.Device.Name,
            TargetQuantity = 1000,
            PlannedStart = Now.Date.AddHours(8),
            PlannedEnd = Now.Date.AddHours(14),
            StartedAt = Now.Date.AddHours(8),
            Status = WorkOrderStatus.Running,
        });
        fixture.AddLog(Now.Date.AddHours(8).AddSeconds(10), 0, 0, workOrderId: 1);
        fixture.AddLog(Now.AddMinutes(-1), 300, 0, workOrderId: 1);

        var evaluation = fixture.Engine.Evaluate(fixture.Device, null, Now, Fixture.Only(AnomalyRuleKind.WorkOrderBehind));

        var evt = Assert.Single(evaluation.Events);
        Assert.Equal(AnomalyRuleKind.WorkOrderBehind, evt.Rule);
        Assert.Contains("WO-001", evt.Summary);
        Assert.InRange(evt.Metrics[0].Observed, 29.9, 30.1);
        Assert.InRange(evt.Metrics[0].Baseline ?? 0, 99.9, 100.1);
    }

    [Fact]
    public void CommunicationLoss_DetectsOfflineCommsOver60Seconds()
    {
        using var fixture = new Fixture();
        fixture.AddRunningAt(Now.AddHours(-1));
        fixture.AddTransition(Now.AddSeconds(-90), 1, 0, offlineCause: 2);

        var evaluation = fixture.Engine.Evaluate(fixture.Device, null, Now, Fixture.Only(AnomalyRuleKind.CommunicationLoss));

        var evt = Assert.Single(evaluation.Events);
        Assert.Equal(AnomalyRuleKind.CommunicationLoss, evt.Rule);
        Assert.Contains("90", evt.Summary);
    }

    [Fact]
    public void DataFrozen_DetectsStaleDataUpdate()
    {
        using var fixture = new Fixture();
        fixture.AddLog(Now.AddSeconds(-180), 10, 0);

        var evaluation = fixture.Engine.Evaluate(fixture.Device, null, Now, Fixture.Only(AnomalyRuleKind.DataFrozen));

        var evt = Assert.Single(evaluation.Events);
        Assert.Equal(AnomalyRuleKind.DataFrozen, evt.Rule);
        Assert.Contains("180", evt.Summary);
    }

    // ──────────── 验收：排除换型 / 计划停机 / 休息时间 ────────────

    [Fact]
    public void Exclusions_SkipBreakPlannedDowntimeAndChangeover()
    {
        using var fixture = new Fixture();
        fixture.AddProductionDropHistory();
        fixture.AddProductionDropCurrent(dropTo: 76);

        var settings = Fixture.Only(AnomalyRuleKind.ProductionDrop);
        Assert.NotEmpty(fixture.Engine.Evaluate(fixture.Device, null, Now, settings).Events);

        // 休息时间
        settings.Exclusions.BreakWindows.Add(new MonitoringTimeRange
        {
            Start = new TimeSpan(13, 45, 0),
            End = new TimeSpan(14, 15, 0),
        });
        Assert.Empty(fixture.Engine.Evaluate(fixture.Device, null, Now, settings).Events);
        settings.Exclusions.BreakWindows.Clear();

        // 计划停机（每日时段与一次性区间）
        settings.Exclusions.PlannedDowntimeWindows.Add(new MonitoringTimeRange
        {
            Start = new TimeSpan(13, 30, 0),
            End = new TimeSpan(14, 30, 0),
        });
        Assert.Empty(fixture.Engine.Evaluate(fixture.Device, null, Now, settings).Events);
        settings.Exclusions.PlannedDowntimeWindows.Clear();
        settings.Exclusions.PlannedDowntimePeriods.Add(new PlannedDowntimePeriod
        {
            From = Now.AddMinutes(-30),
            To = Now.AddMinutes(30),
        });
        Assert.Empty(fixture.Engine.Evaluate(fixture.Device, null, Now, settings).Events);
        settings.Exclusions.PlannedDowntimePeriods.Clear();

        // 换型：工单启动后 15 分钟保护期内排除，超过后恢复检测
        var order = new WorkOrder
        {
            Id = 2,
            OrderNo = "WO-002",
            DeviceId = fixture.Device.Id,
            TargetQuantity = 100,
            PlannedStart = Now.AddMinutes(-10),
            PlannedEnd = Now.AddHours(2),
            StartedAt = Now.AddMinutes(-10),
            Status = WorkOrderStatus.Running,
        };
        fixture.WorkOrders.WorkOrders.Add(order);
        Assert.Empty(fixture.Engine.Evaluate(fixture.Device, null, Now, settings).Events);

        order.StartedAt = Now.AddMinutes(-60);
        Assert.NotEmpty(fixture.Engine.Evaluate(fixture.Device, null, Now, settings).Events);
    }

    // ──────────── 验收：数据量不足时明确显示无法建立基线 ────────────

    [Fact]
    public void InsufficientData_ReportsBaselineUnavailable()
    {
        using var fixture = new Fixture();
        fixture.AddProductionDropCurrent(dropTo: 70);

        var evaluation = fixture.Engine.Evaluate(fixture.Device, null, Now, Fixture.Only(AnomalyRuleKind.ProductionDrop));

        Assert.Empty(evaluation.Events);
        var notice = Assert.Single(evaluation.BaselineNotices);
        Assert.Equal(AnomalyRuleKind.ProductionDrop, notice.Rule);
        Assert.Equal(0, notice.SampleCount);
        Assert.Equal(3, notice.RequiredSamples);
        Assert.Contains("无法建立基线", notice.Message);
    }

    // ──────────── 验收：相同事件不重复弹窗 / 暂时忽略 ────────────

    [Fact]
    public async Task SameEvent_DoesNotRepeatNotification_AndIgnoreSuppresses()
    {
        using var fixture = new Fixture();
        fixture.AddLog(Now.AddSeconds(-180), 10, 0);
        fixture.EnableOnly(AnomalyRuleKind.DataFrozen);

        await fixture.Service.RunOnceAsync(Now);
        Assert.Single(fixture.Raised);

        // 相同事件在去重窗口内不再重复弹窗
        await fixture.Service.RunOnceAsync(Now.AddSeconds(15));
        Assert.Single(fixture.Raised);
        Assert.Single(fixture.Dialog.Warnings);

        // 暂时忽略 60 分钟：即使去重窗口（30 分钟）已过也不提醒
        fixture.Service.Ignore(fixture.Raised[0].Id, Now.AddSeconds(16));
        await fixture.Service.RunOnceAsync(Now.AddMinutes(31));
        Assert.Single(fixture.Raised);

        // 忽略与去重窗口均过期后，异常仍然存在时重新提醒
        await fixture.Service.RunOnceAsync(Now.AddMinutes(65));
        Assert.Equal(2, fixture.Raised.Count);
    }

    // ──────────── 验收：AI 模型断开时检测仍运行 / 仅确认后调用大模型 ────────────

    [Fact]
    public async Task LlmDisconnected_DetectionStillRunsWithFallbackExplanation()
    {
        var chat = new FakeChat(error: new InvalidOperationException("connection refused"));
        using var fixture = new Fixture(chat);
        fixture.Settings.AiModel.Enabled = true;
        fixture.Settings.AiModel.EndpointUrl = "http://127.0.0.1:9/v1";
        fixture.AddProductionDropHistory();
        fixture.AddProductionDropCurrent(dropTo: 76);
        fixture.EnableOnly(AnomalyRuleKind.ProductionDrop);

        var stopwatch = Stopwatch.StartNew();
        await fixture.Service.RunOnceAsync(Now);
        stopwatch.Stop();

        var evt = Assert.Single(fixture.Raised);
        Assert.False(evt.UsedLlm);
        Assert.Equal(AssistantMonitoringVocabulary.FallbackExplanation(AnomalyRuleKind.ProductionDrop), evt.Explanation);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"规则提醒发布耗时过长：{stopwatch.Elapsed}");

        await fixture.Service.WaitForExplanationQueueAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, chat.Calls);
        var stored = Assert.Single(fixture.Service.GetRecentEvents());
        Assert.False(stored.UsedLlm);
        Assert.Equal(AssistantMonitoringVocabulary.FallbackExplanation(AnomalyRuleKind.ProductionDrop), stored.Explanation);
    }

    [Fact]
    public async Task LlmAvailable_IsOnlyCalledAfterAnomalyIsConfirmed()
    {
        var chat = new FakeChat(reply: "建议优先检查夹具气路与到位传感器。");
        using var fixture = new Fixture(chat);
        fixture.Settings.AiModel.Enabled = true;
        fixture.Settings.AiModel.EndpointUrl = "http://127.0.0.1:11434/v1";
        fixture.AddProductionDropHistory();
        fixture.EnableOnly(AnomalyRuleKind.ProductionDrop);

        // 当前产量正常：不调用大模型
        fixture.AddProductionDropCurrent(dropTo: 102);
        await fixture.Service.RunOnceAsync(Now);
        Assert.Empty(fixture.Raised);
        Assert.Equal(0, chat.Calls);

        // 出现异常后立即发布规则提醒，并在后台异步补充大模型解释
        using var anomalyFixture = new Fixture(chat);
        anomalyFixture.Settings.AiModel.Enabled = true;
        anomalyFixture.Settings.AiModel.EndpointUrl = "http://127.0.0.1:11434/v1";
        anomalyFixture.AddProductionDropHistory();
        anomalyFixture.AddProductionDropCurrent(dropTo: 76);
        anomalyFixture.EnableOnly(AnomalyRuleKind.ProductionDrop);
        AnomalyEvent? updated = null;
        anomalyFixture.Service.EventUpdated += evt => updated = evt;

        await anomalyFixture.Service.RunOnceAsync(Now);
        var immediate = Assert.Single(anomalyFixture.Raised);
        Assert.False(immediate.UsedLlm);

        await anomalyFixture.Service.WaitForExplanationQueueAsync(TimeSpan.FromSeconds(2));
        Assert.NotNull(updated);
        Assert.True(updated!.UsedLlm);
        Assert.Equal("建议优先检查夹具气路与到位传感器。", updated.Explanation);
        var stored = Assert.Single(anomalyFixture.Service.GetRecentEvents());
        Assert.True(stored.UsedLlm);
        Assert.Equal("建议优先检查夹具气路与到位传感器。", stored.Explanation);
        Assert.Equal(1, chat.Calls);
    }

    [Fact]
    public async Task SlowOrTimeoutLlm_PublishesRuleNotificationsWithinOneSecond_ForTenAnomalies()
    {
        var chat = new FakeChat(delay: TimeSpan.FromSeconds(2), error: new TimeoutException("LLM timeout"));
        using var fixture = new Fixture(chat);
        fixture.Settings.AiModel.Enabled = true;
        fixture.Settings.AiModel.EndpointUrl = "http://127.0.0.1:11434/v1";
        fixture.EnableOnly(AnomalyRuleKind.AlarmFrequency);

        // 构造 10 台设备同时触发高频报警异常
        fixture.Devices.Devices.Clear();
        for (var d = 1; d <= 10; d++)
        {
            var dev = new Device { Id = $"dev-{d}", Name = $"设备{d:00}", TargetCycle = 100 };
            fixture.Devices.Devices.Add(dev);
            for (var i = 0; i < 5; i++)
            {
                fixture.Memory.AlarmEvents.Add(new AlarmEventRecord
                {
                    DeviceId = dev.Id,
                    DeviceName = dev.Name,
                    AlarmId = "A1",
                    AlarmName = "夹具到位超时",
                    EventType = AlarmEventType.Triggered,
                    EventTime = Now.AddMinutes(-9 + i),
                });
            }
        }

        var stopwatch = Stopwatch.StartNew();
        await fixture.Service.RunOnceAsync(Now);
        stopwatch.Stop();

        Assert.Equal(10, fixture.Raised.Count);
        Assert.All(fixture.Raised, evt =>
        {
            Assert.False(evt.UsedLlm);
            Assert.Equal(AssistantMonitoringVocabulary.FallbackExplanation(evt.Rule), evt.Explanation);
        });
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"10 个异常发布耗时超过 1 秒：{stopwatch.Elapsed}");
    }

    // ──────────── 验收：支持关闭主动监测 ────────────

    [Fact]
    public async Task Monitoring_CanBeDisabled()
    {
        using var fixture = new Fixture();
        fixture.AddProductionDropHistory();
        fixture.AddProductionDropCurrent(dropTo: 76);
        fixture.EnableOnly(AnomalyRuleKind.ProductionDrop);
        fixture.Settings.EnableProactiveMonitoring = false;

        await fixture.Service.RunOnceAsync(Now);

        Assert.Empty(fixture.Raised);
        Assert.Empty(fixture.Service.GetRecentEvents());
        Assert.Empty(fixture.Dialog.Warnings);
    }

    // ──────────── 验收：后台运行，不阻塞调用方 / 不影响 PLC 采集线程 ────────────

    [Fact]
    public async Task Start_RunsInBackground_DoesNotBlockCaller()
    {
        using var fixture = new Fixture();
        // 后台循环使用真实时钟，因此按当前时间对齐构造历史基线与当前窗口数据
        var realNow = DateTime.Now;
        var anchor = new DateTime(realNow.Year, realNow.Month, realNow.Day, realNow.Hour, realNow.Minute / 15 * 15, 0);
        for (var offset = 1; offset <= 3; offset++)
        {
            var day = anchor.AddDays(-offset);
            fixture.AddLog(day.AddMinutes(-29), 0, 0);
            fixture.AddLog(day, 100, 0);
        }
        fixture.AddLog(anchor.AddMinutes(-29), 0, 0);
        fixture.AddLog(anchor, 76, 0);

        var blocking = new BlockingHistoryService(fixture.Memory);
        var baselines = new ProductionBaselineService(blocking);
        var engine = new AnomalyDetectionEngine(blocking, baselines, new AnomalySeverityEvaluator(), fixture.WorkOrders, fixture.Settings);
        var notifications = new AnomalyNotificationService(null, fixture.Settings, fixture.Dialog);
        var raised = new List<AnomalyEvent>();
        notifications.NotificationRaised += evt => raised.Add(evt);
        var settings = new AnomalyMonitoringSettings();
        foreach (var rule in Enum.GetValues<AnomalyRuleKind>())
        {
            if (rule != AnomalyRuleKind.ProductionDrop)
                settings.DisabledRules.Add(rule);
        }
        using var service = new AssistantMonitoringService(
            fixture.Settings, fixture.Devices, engine, new AnomalyDeduplicator(), notifications);
        service.Settings.DisabledRules.Clear();
        foreach (var rule in settings.DisabledRules)
            service.Settings.DisabledRules.Add(rule);
        service.Settings.Thresholds.DetectionIntervalSeconds = 5;

        var stopwatch = Stopwatch.StartNew();
        service.Start();
        stopwatch.Stop();

        Assert.True(stopwatch.ElapsedMilliseconds < 500, $"Start 阻塞调用方：{stopwatch.ElapsedMilliseconds}ms");
        Assert.True(service.IsRunning);

        blocking.Release();
        for (var i = 0; i < 100 && raised.Count == 0; i++)
            await Task.Delay(50);
        Assert.Single(raised);

        await service.StopAsync();
        Assert.False(service.IsRunning);
    }

    // ──────────── 配置持久化与按设备/产品/班次覆盖 ────────────

    [Fact]
    public void Settings_PersistThresholdsAndResolveOverrides()
    {
        var configDirectory = "KanbanMonitoringSettingsTests_" + Guid.NewGuid().ToString("N");
        var appSettings = new AppSettings { ConfigDirectory = configDirectory };
        try
        {
            var defaults = new AnomalyThresholds();
            Assert.Equal(20.0, defaults.ProductionDropPercent);
            Assert.Equal(15.0, defaults.CycleTimeIncreasePercent);
            Assert.Equal(10.0, defaults.OeeDropPoints);
            Assert.Equal(5, defaults.AlarmRepeatCount);
            Assert.Equal(10, defaults.AlarmWindowMinutes);
            Assert.Equal(10, defaults.LongDowntimeMinutes);
            Assert.Equal(2.0, defaults.MicroStopMultiplier);
            Assert.Equal(3.0, defaults.YieldDropPoints);
            Assert.Equal(15.0, defaults.WorkOrderBehindPercent);
            Assert.Equal(60, defaults.CommunicationLossSeconds);
            Assert.Equal(60, defaults.DataFrozenSeconds);
            Assert.True(defaults.DetectionIntervalSeconds <= 60);

            var settings = new AnomalyMonitoringSettings();
            settings.Thresholds.LongDowntimeMinutes = 12;
            settings.DeviceOverrides["dev-1"] = new AnomalyThresholds { LongDowntimeMinutes = 5 };
            settings.ProductOverrides["RobotCell"] = new AnomalyThresholds { LongDowntimeMinutes = 8 };
            settings.ShiftOverrides["白班"] = new AnomalyThresholds { LongDowntimeMinutes = 9 };
            settings.Save(appSettings);

            var loaded = AnomalyMonitoringSettings.Load(appSettings);
            Assert.Equal(12, loaded.Thresholds.LongDowntimeMinutes);
            Assert.Equal(5, loaded.DeviceOverrides["dev-1"].LongDowntimeMinutes);

            var device = new Device { Id = "dev-1", Name = "设备03", MachineType = "RobotCell" };
            Assert.Equal(5, loaded.ResolveThresholds(device, "白班").LongDowntimeMinutes);

            var otherDevice = new Device { Id = "dev-2", Name = "设备04", MachineType = "RobotCell" };
            Assert.Equal(9, loaded.ResolveThresholds(otherDevice, "白班").LongDowntimeMinutes);
            Assert.Equal(8, loaded.ResolveThresholds(otherDevice, "夜班").LongDowntimeMinutes);
        }
        finally
        {
            var root = Path.Combine(AppSettings.DataRoot, configDirectory);
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    // ──────────── 测试夹具 ────────────

    private sealed class Fixture : IDisposable
    {
        private readonly string _configDirectory;

        public Fixture(ILocalLlamaChatClient? chat = null)
        {
            _configDirectory = "KanbanMonitoringTests_" + Guid.NewGuid().ToString("N");
            Settings = new AppSettings { ConfigDirectory = _configDirectory };
            Memory = new InMemoryHistoryService();
            Devices = new DeviceRepository(Settings);
            Device = new Device { Id = "dev-1", Name = "设备03", TargetCycle = 300, MachineType = "RobotCell" };
            Devices.Devices.Add(Device);
            Runtime = new DeviceRuntime(Device);
            WorkOrders = new WorkOrderRepository(new DatabaseProvider(Settings), TestMapper.Instance);
            Baselines = new ProductionBaselineService(Memory);
            Severity = new AnomalySeverityEvaluator();
            Dedupe = new AnomalyDeduplicator();
            Dialog = new RecordingDialog();
            Engine = new AnomalyDetectionEngine(Memory, Baselines, Severity, WorkOrders, Settings);
            Notifications = new AnomalyNotificationService(chat, Settings, Dialog);
            Notifications.NotificationRaised += evt => Raised.Add(evt);
            Service = new AssistantMonitoringService(Settings, Devices, Engine, Dedupe, Notifications);
        }

        public AppSettings Settings { get; }
        public InMemoryHistoryService Memory { get; }
        public DeviceRepository Devices { get; }
        public Device Device { get; }
        public DeviceRuntime Runtime { get; }
        public WorkOrderRepository WorkOrders { get; }
        public ProductionBaselineService Baselines { get; }
        public AnomalySeverityEvaluator Severity { get; }
        public AnomalyDeduplicator Dedupe { get; }
        public RecordingDialog Dialog { get; }
        public AnomalyDetectionEngine Engine { get; }
        public AnomalyNotificationService Notifications { get; }
        public AssistantMonitoringService Service { get; }
        public List<AnomalyEvent> Raised { get; } = [];

        public static AnomalyMonitoringSettings Only(params AnomalyRuleKind[] rules)
        {
            var settings = new AnomalyMonitoringSettings();
            foreach (var rule in Enum.GetValues<AnomalyRuleKind>())
            {
                if (!rules.Contains(rule))
                    settings.DisabledRules.Add(rule);
            }
            return settings;
        }

        public void EnableOnly(params AnomalyRuleKind[] rules)
        {
            Service.Settings.DisabledRules.Clear();
            foreach (var rule in Enum.GetValues<AnomalyRuleKind>())
            {
                if (!rules.Contains(rule))
                    Service.Settings.DisabledRules.Add(rule);
            }
        }

        public void AddProductionDropHistory(int baselineOk = 100, int days = 3)
        {
            for (var offset = 1; offset <= days; offset++)
                AddWindowProduction(Now.Date.AddDays(-offset), baselineOk);
        }

        public void AddProductionDropCurrent(int dropTo)
            => AddWindowProduction(Now.Date, dropTo);

        public void AddWindowProduction(DateTime day, int ok, int ng = 0, int? workOrderId = null)
        {
            var from = day.Date.AddHours(13).AddMinutes(30);
            var to = day.Date.AddHours(14);
            AddLog(from.AddSeconds(10), 0, 0, workOrderId);
            AddLog(to, ok, ng, workOrderId);
        }

        public void AddShiftProduction(DateTime day, int ok, int ng = 0, int? workOrderId = null, DateTime? end = null)
        {
            var from = day.Date.AddHours(8);
            var to = end ?? day.Date.AddHours(20);
            AddLog(from.AddSeconds(10), 0, 0, workOrderId);
            AddLog(to, ok, ng, workOrderId);
        }

        public ProductionLog AddLog(DateTime timestamp, int ok, int ng, int? workOrderId = null, string shiftName = "白班")
        {
            var log = new ProductionLog
            {
                DeviceId = Device.Id,
                DeviceName = Device.Name,
                ShiftName = shiftName,
                WorkOrderId = workOrderId,
                OkProduction = ok,
                NgProduction = ng,
                StatusWord = 1,
                Timestamp = timestamp,
            };
            Memory.ProductionLogs.Add(log);
            return log;
        }

        public void AddTransition(DateTime time, int fromState, int toState, int offlineCause = 0)
        {
            Memory.StatusTransitions.Add(new StatusTransitionRecord
            {
                DeviceId = Device.Id,
                DeviceName = Device.Name,
                PreviousState = fromState,
                CurrentState = toState,
                EventTime = time,
                ShiftName = "白班",
                OfflineCause = offlineCause,
            });
        }

        public void AddRunningAt(DateTime time) => AddTransition(time, 0, 1);

        public void AddAlarm(DateTime time, string alarmId, string alarmName)
        {
            Memory.AlarmEvents.Add(new AlarmEventRecord
            {
                DeviceId = Device.Id,
                DeviceName = Device.Name,
                AlarmId = alarmId,
                AlarmName = alarmName,
                PlcAddress = "M100",
                EventType = AlarmEventType.Triggered,
                EventTime = time,
                ShiftName = "白班",
            });
        }

        public void Dispose()
        {
            Service.Dispose();
            SqliteConnection.ClearAllPools();
            var root = Path.Combine(AppSettings.DataRoot, _configDirectory);
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class FakeChat : ILocalLlamaChatClient
    {
        private readonly string? _reply;
        private readonly Exception? _error;
        private readonly TimeSpan _delay;

        public FakeChat(string? reply = null, Exception? error = null, TimeSpan delay = default)
        {
            _reply = reply;
            _error = error;
            _delay = delay;
        }

        public int Calls { get; private set; }

        public async Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (_delay > TimeSpan.Zero)
                await Task.Delay(_delay, cancellationToken).ConfigureAwait(false);
            if (_error is not null)
                throw _error;
            return _reply ?? string.Empty;
        }

        public IAsyncEnumerable<string> StreamAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint,
            IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools,
            bool allowTools,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class RecordingDialog : IDialogService
    {
        public List<string> Warnings { get; } = [];

        public MessageBoxResult Show(string message, string title, MessageBoxButton buttons, MessageBoxImage icon) => MessageBoxResult.OK;
        public void NotifySuccess(string message) { }
        public void NotifyWarning(string message) => Warnings.Add(message);
        public void NotifyError(string message) { }
        public void NotifyInfo(string message) { }
        public string? ShowSaveFileDialog(string title, string defaultFileName, string filter) => null;
        public string? ShowOpenFileDialog(string title, string filter) => null;
        public DeviceConfigError? ShowConfigErrors(IReadOnlyList<DeviceConfigError> errors) => null;
        public string? ShowPasswordInput(string title, string message) => null;
        public WorkOrder? ShowWorkOrderEditor(WorkOrder? template, IReadOnlyList<(string Id, string Name)>? availableDevices = null) => null;
        public WorkOrderContinueChoice ShowWorkOrderContinue(WorkOrder completed, IReadOnlyList<WorkOrder> selectableOrders) => WorkOrderContinueChoice.Dismissed;
    }

    /// <summary>在首次历史查询时阻塞，用于验证监测服务在后台线程运行、不阻塞调用方。</summary>
    private sealed class BlockingHistoryService : IHistoryService
    {
        private readonly IHistoryService _inner;
        private readonly ManualResetEventSlim _gate = new(false);

        public BlockingHistoryService(IHistoryService inner) => _inner = inner;

        public void Release() => _gate.Set();

        public List<ProductionLog> QueryProductionLogs(DateTime from, DateTime to, string? deviceId = null, string? shiftName = null)
        {
            _gate.Wait(TimeSpan.FromSeconds(5));
            return _inner.QueryProductionLogs(from, to, deviceId, shiftName);
        }

        public List<ProductionLog> QueryProductionLogsByWorkOrder(int workOrderId) => _inner.QueryProductionLogsByWorkOrder(workOrderId);
        public ProductionLog? GetLatestProductionBefore(string deviceId, DateTime before, string shiftName) => _inner.GetLatestProductionBefore(deviceId, before, shiftName);
        public Dictionary<string, List<ProductionLog>> QueryProductionLogsBatch(DateTime from, DateTime to, IReadOnlyList<string> deviceIds) => _inner.QueryProductionLogsBatch(from, to, deviceIds);
        public void LogProduction(ProductionLog log) => _inner.LogProduction(log);
        public (List<ProductionLog> Items, int Total) QueryProductionLogsPaged(DateTime from, DateTime to, string? deviceId, string? shiftName, int page, int pageSize) => _inner.QueryProductionLogsPaged(from, to, deviceId, shiftName, page, pageSize);
        public ProductionLog? QueryLatestProductionLog(DateTime from, DateTime to, string? deviceId, string? shiftName) => _inner.QueryLatestProductionLog(from, to, deviceId, shiftName);
        public List<AlarmEventRecord> QueryAlarmEvents(DateTime from, DateTime to, string? deviceId = null, string? shiftName = null) => _inner.QueryAlarmEvents(from, to, deviceId, shiftName);
        public Dictionary<string, List<AlarmEventRecord>> QueryAlarmEventsBatch(DateTime from, DateTime to, IReadOnlyList<string> deviceIds) => _inner.QueryAlarmEventsBatch(from, to, deviceIds);
        public AlarmEventRecord? GetLatestAlarmEvent(string alarmId) => _inner.GetLatestAlarmEvent(alarmId);
        public AlarmEventRecord? GetLatestAlarmEventStrict(string alarmId) => _inner.GetLatestAlarmEventStrict(alarmId);
        public bool LogAlarmEvent(string deviceId, string deviceName, string alarmId, string alarmName, string plcAddress, AlarmEventType eventType, DateTime eventTime, string? shiftName = null) => _inner.LogAlarmEvent(deviceId, deviceName, alarmId, alarmName, plcAddress, eventType, eventTime, shiftName);
        public List<AlarmEventRecord> QueryAlarmEventsStrict(DateTime from, DateTime to, string? deviceId = null, string? shiftName = null) => _inner.QueryAlarmEventsStrict(from, to, deviceId, shiftName);
        public (List<AlarmEventRecord> Items, int Total) QueryAlarmEventsPaged(DateTime from, DateTime to, string? deviceId, string? shiftName, int page, int pageSize, string? alarmName = null) => _inner.QueryAlarmEventsPaged(from, to, deviceId, shiftName, page, pageSize, alarmName);
        public List<ActiveAlarmStateRecord> QueryActiveAlarmStates(string? deviceId = null) => _inner.QueryActiveAlarmStates(deviceId);
        public List<StatusTransitionRecord> QueryStatusTransitions(string deviceId, DateTime from, DateTime to, string? shiftName = null) => _inner.QueryStatusTransitions(deviceId, from, to, shiftName);
        public StatusTransitionRecord? GetLatestStatusBefore(string deviceId, DateTime before, string? shiftName = null) => _inner.GetLatestStatusBefore(deviceId, before, shiftName);
        public Dictionary<string, List<StatusTransitionRecord>> QueryStatusTransitionsBatch(DateTime from, DateTime to, IReadOnlyList<string> deviceIds) => _inner.QueryStatusTransitionsBatch(from, to, deviceIds);
        public bool LogStatusTransition(string deviceId, string deviceName, int previousState, int currentState, DateTime eventTime, string? shiftName = null, int offlineCause = 0) => _inner.LogStatusTransition(deviceId, deviceName, previousState, currentState, eventTime, shiftName, offlineCause);
        public (List<StatusTransitionRecord> Items, int Total) QueryStatusTransitionsPaged(string deviceId, DateTime from, DateTime to, string? shiftName, int page, int pageSize) => _inner.QueryStatusTransitionsPaged(deviceId, from, to, shiftName, page, pageSize);
        public (List<DefectSnapshotRecord> Items, int Total) QueryDefectSnapshotsPaged(DateTime from, DateTime to, string deviceId, int page, int pageSize) => _inner.QueryDefectSnapshotsPaged(from, to, deviceId, page, pageSize);
        public HistoryDiagnosticsSnapshot GetDiagnosticsSnapshot() => _inner.GetDiagnosticsSnapshot();
    }
}
