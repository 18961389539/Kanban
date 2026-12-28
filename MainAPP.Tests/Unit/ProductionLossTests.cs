using System.IO;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>
/// P1-03 生产损失及经济价值分析：四类损失拆解、改善机会自动排名、收益估算与估算前提标注。
/// </summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class ProductionLossTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 11, 0, 0);

    // ── 四类损失：按目标产能与状态时长/产量的确定性拆解 ──

    [Fact]
    public void FourLosses_DecomposeCapacityLoss_Additively()
    {
        using var fixture = new Fixture();
        // 昨天 00:00 至 24:00（约 1 天），目标产能 300 件/小时
        // 状态：运行 22h、报警 1h、待机 1h、离线 0h
        // 理论产能 = 300 × 24 = 7200 件；实际合格 6000 件、不良 100 件
        fixture.SeedDay(
            runHours: 22, alarmHours: 1, pausedHours: 1,
            ok: 6000, ng: 100,
            alarms: [("夹具伸出超时", 2), ("机器人等待超时", 1)]);

        var capacity = fixture.Analyzer.Analyze(ProductionLossKind.Capacity, Now, "昨天", null, null);
        var quality = fixture.Analyzer.Analyze(ProductionLossKind.Quality, Now, "昨天", null, null);
        var speed = fixture.Analyzer.Analyze(ProductionLossKind.Speed, Now, "昨天", null, null);
        var idle = fixture.Analyzer.Analyze(ProductionLossKind.Idle, Now, "昨天", null, null);

        // 空闲 = 300×(1+1)=600，速度 = max(0, 300×22 − 6100)=500，质量 = 100，合计 = 1200 = 7200 − 6000
        var window = fixture.Analyzer.Rank(Now, "昨天", null, null).Window;
        Assert.Single(window.Entries);
        var entry = window.Entries[0];
        Assert.Equal(7200m, entry.TheoreticalOutput, 1);
        Assert.Equal(6000, entry.Ok);
        Assert.Equal(100, entry.Ng);
        Assert.Equal(600m, entry.IdleLoss, 1);
        Assert.Equal(300m, entry.AlarmLoss, 1);
        Assert.Equal(300m, entry.PausedLoss, 1);
        Assert.Equal(500m, entry.SpeedLoss, 1);
        Assert.Equal(100m, entry.QualityLoss, 1);
        Assert.Equal(1200m, entry.CapacityLoss, 1);
        Assert.Equal(entry.IdleLoss + entry.SpeedLoss + entry.QualityLoss, entry.CapacityLoss);

        Assert.Contains("总产能损失 1200 件", capacity);
        Assert.Contains("损失拆解：空闲 600 件（报警 300 + 待机 300），速度 500 件，质量 100 件", capacity);
        Assert.Contains("质量损失（可挽回合格品上限）100 件", quality);
        Assert.Contains("速度损失 500 件", speed);
        Assert.Contains("空闲损失 600 件（报警 300 + 待机 300）", idle);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseTheoretical, capacity);
    }

    [Fact]
        public void FourLosses_MultipleDevices_RespectDeviceFilter()
        {
            using var fixture = new Fixture();
            fixture.Devices.Devices.Add(fixture.OtherDevice);
            fixture.SeedDay(22, 1, 1, 6000, 100, [("夹具伸出超时", 2)], device: fixture.Device);
        fixture.SeedDay(22, 1, 1, 6000, 100, [("气压低", 1)], device: fixture.OtherDevice);

        var text = fixture.Analyzer.Analyze(ProductionLossKind.Capacity, Now, "昨天", "ABB机器人工作站", null);
        Assert.Contains("ABB机器人工作站", text);
        Assert.DoesNotContain("冲压机1", text);
    }

    [Fact]
    public void NoTargetCapacity_ReturnsGuidanceInsteadOfFabricatedLoss()
    {
        using var fixture = new Fixture();
        fixture.Device.TargetCycle = 0;
        var text = fixture.Analyzer.Analyze(ProductionLossKind.Capacity, Now, "昨天", null, null);
        Assert.Equal(AssistantLossAnalysisVocabulary.NoTargetCapacity, text);
    }

    [Fact]
    public void UnparseableTime_ReturnsErrorWithoutFallbackToToday()
    {
        using var fixture = new Fixture();
        fixture.SeedDay(22, 1, 1, 6000, 100, [("夹具伸出超时", 1)]);
        var text = fixture.Analyzer.Analyze(ProductionLossKind.Capacity, Now, "不存在的日期", null, null);
        Assert.Equal(AssistantLossAnalysisVocabulary.InvalidTime, text);
    }

    // ── 改善机会排名：每日理论损失 × 预计可恢复比例 = 每日可恢复产量 ──

    [Fact]
    public void Rank_AutoGeneratesPriorityByDailyRecoverableOutput()
    {
        using var fixture = new Fixture();
        fixture.SeedDay(22, 1, 1, 6000, 100, [("夹具伸出超时", 2), ("机器人等待超时", 1)]);

        var ranking = fixture.Analyzer.Rank(Now, "昨天", null, null);
        // 有名报警按触发次数分摊 300 件报警损失：夹具 200×50%=100、机器人等待 100×50%=50
        // 待机 300×40%=120；质量 100×70%=70；速度 500×30%=150
        Assert.Equal(5, ranking.Opportunities.Count);
        Assert.Equal("节拍偏慢", ranking.Opportunities[0].Name);
        Assert.Equal(150m, ranking.Opportunities[0].DailyRecoverableOutput);
        Assert.Equal("待机等待", ranking.Opportunities[1].Name);
        Assert.Equal(120m, ranking.Opportunities[1].DailyRecoverableOutput);
        Assert.Equal("夹具伸出超时", ranking.Opportunities[2].Name);
        Assert.Equal(100m, ranking.Opportunities[2].DailyRecoverableOutput);
        Assert.Equal("质量不良", ranking.Opportunities[3].Name);
        Assert.Equal(70m, ranking.Opportunities[3].DailyRecoverableOutput);
        Assert.Equal("机器人等待超时", ranking.Opportunities[4].Name);
        Assert.Equal(50m, ranking.Opportunities[4].DailyRecoverableOutput);
        Assert.Equal(1200m, ranking.TotalDailyTheoreticalLoss);
        Assert.Equal(490m, ranking.TotalDailyRecoverableOutput);
        Assert.All(ranking.Opportunities, item =>
            Assert.Equal(decimal.Round(item.DailyTheoreticalLoss * item.RecoveryRatio, 0, MidpointRounding.AwayFromZero),
                item.DailyRecoverableOutput));

        var text = fixture.Analyzer.FormatRank(ranking);
        Assert.Contains("改善机会排名", text);
        Assert.Contains("| 1 | 节拍偏慢 | 500 | 30.0% | 150 |", text);
        Assert.Contains("预计每日可恢复 490 件", text);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseHeader, text);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseTheoretical, text);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseRatio, text);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseAllocation, text);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseNoProfit, text);
        Assert.Contains("单件贡献利润", text);
    }

    [Fact]
    public void Rank_AllocatesAlarmLossByActualDowntime_RatherThanTriggerCount()
    {
        using var fixture = new Fixture();
        fixture.Device.TargetCycle = 60; // 60 件/小时
        var dayStart = Now.Date.AddDays(-1);
        var dayEnd = Now.Date;
        fixture.History.ProductionLogs.Add(new ProductionLog
        {
            DeviceId = fixture.Device.Id, DeviceName = fixture.Device.Name, ShiftName = "白班",
            Timestamp = dayStart.AddMinutes(5), OkProduction = 0, NgProduction = 0,
        });
        fixture.History.ProductionLogs.Add(new ProductionLog
        {
            DeviceId = fixture.Device.Id, DeviceName = fixture.Device.Name, ShiftName = "白班",
            Timestamp = dayEnd.AddMinutes(-1), OkProduction = 1408, NgProduction = 0,
        });

        // 总停机时间：90秒（光电传感器异常 9次×10秒） + 1800秒（机械夹具卡死 1次×30分钟） = 1890秒
        var cursor = dayStart.AddHours(1);
        fixture.History.StatusTransitions.Add(new StatusTransitionRecord
        {
            DeviceId = fixture.Device.Id, DeviceName = fixture.Device.Name, ShiftName = "白班",
            EventTime = dayStart, PreviousState = 0, CurrentState = (int)DeviceStatus.Running,
        });
        void AddAlarmWithDuration(string alarmId, string alarmName, TimeSpan duration)
        {
            fixture.History.StatusTransitions.Add(new StatusTransitionRecord
            {
                DeviceId = fixture.Device.Id, DeviceName = fixture.Device.Name, ShiftName = "白班",
                EventTime = cursor, PreviousState = (int)DeviceStatus.Running, CurrentState = (int)DeviceStatus.Alarm,
            });
            fixture.History.AlarmEvents.Add(new AlarmEventRecord
            {
                DeviceId = fixture.Device.Id, DeviceName = fixture.Device.Name, ShiftName = "白班",
                AlarmId = alarmId, AlarmName = alarmName, EventType = AlarmEventType.Triggered, EventTime = cursor,
            });
            cursor = cursor.Add(duration);
            fixture.History.AlarmEvents.Add(new AlarmEventRecord
            {
                DeviceId = fixture.Device.Id, DeviceName = fixture.Device.Name, ShiftName = "白班",
                AlarmId = alarmId, AlarmName = alarmName, EventType = AlarmEventType.Recovered, EventTime = cursor,
            });
            fixture.History.StatusTransitions.Add(new StatusTransitionRecord
            {
                DeviceId = fixture.Device.Id, DeviceName = fixture.Device.Name, ShiftName = "白班",
                EventTime = cursor, PreviousState = (int)DeviceStatus.Alarm, CurrentState = (int)DeviceStatus.Running,
            });
            cursor = cursor.AddMinutes(5);
        }

        for (var i = 0; i < 9; i++)
            AddAlarmWithDuration("AL-PHOTO", "光电传感器异常", TimeSpan.FromSeconds(10));
        AddAlarmWithDuration("AL-CLAMP", "机械夹具卡死", TimeSpan.FromMinutes(30));

        var ranking = fixture.Analyzer.Rank(Now, "昨天", null, null);
        var clamp = Assert.Single(ranking.Opportunities, o => o.Name == "机械夹具卡死");
        var photo = Assert.Single(ranking.Opportunities, o => o.Name == "光电传感器异常");

        Assert.Equal(30.0m, clamp.DailyTheoreticalLoss);
        Assert.Equal(1.5m, photo.DailyTheoreticalLoss);
        Assert.True(clamp.DailyRecoverableOutput > photo.DailyRecoverableOutput);
    }

    [Fact]
    public void LineBottleneckAnalyzer_IdentifiesUpstreamCause_WaitingDownstream_BufferBenefit_AndMissingData()
    {
        using var fixture = new Fixture();
        fixture.Settings.LineTopology = Kanban.Analysis.ProductionLineTopology.Serial;
        fixture.Device.Name = "上料工位";
        fixture.Device.TargetCycle = 100;
        var station2 = new Device { Id = "dev-2", Name = "装配工位", TargetCycle = 100 };
        fixture.Devices.Devices.Add(station2);

        var start = Now.AddHours(-4);
        var end = Now;

        // 上料工位运行 3h 产出 300 件（运行期节拍 100/h 达标），报警 1h
        fixture.History.ProductionLogs.Add(new ProductionLog
        {
            DeviceId = fixture.Device.Id, DeviceName = fixture.Device.Name, ShiftName = "白班",
            Timestamp = start.AddMinutes(1), OkProduction = 0, NgProduction = 0,
        });
        fixture.History.ProductionLogs.Add(new ProductionLog
        {
            DeviceId = fixture.Device.Id, DeviceName = fixture.Device.Name, ShiftName = "白班",
            Timestamp = end.AddMinutes(-1), OkProduction = 300, NgProduction = 0,
        });
        fixture.History.StatusTransitions.Add(new StatusTransitionRecord
        {
            DeviceId = fixture.Device.Id, DeviceName = fixture.Device.Name, ShiftName = "白班",
            EventTime = start, PreviousState = 0, CurrentState = (int)DeviceStatus.Running,
        });
        fixture.History.StatusTransitions.Add(new StatusTransitionRecord
        {
            DeviceId = fixture.Device.Id, DeviceName = fixture.Device.Name, ShiftName = "白班",
            EventTime = start.AddHours(2), PreviousState = (int)DeviceStatus.Running, CurrentState = (int)DeviceStatus.Alarm,
        });
        fixture.History.StatusTransitions.Add(new StatusTransitionRecord
        {
            DeviceId = fixture.Device.Id, DeviceName = fixture.Device.Name, ShiftName = "白班",
            EventTime = start.AddHours(3), PreviousState = (int)DeviceStatus.Alarm, CurrentState = (int)DeviceStatus.Running,
        });
        fixture.History.AlarmEvents.Add(new AlarmEventRecord
        {
            DeviceId = fixture.Device.Id, DeviceName = fixture.Device.Name, ShiftName = "白班",
            AlarmId = "AL-FEED", AlarmName = "上料卡料", EventType = AlarmEventType.Triggered, EventTime = start.AddHours(2),
        });

        // 装配工位（末站）运行 3h 产出 300 件（运行期节拍 100/h 达标），但在上料报警的 1h 内处于 Paused（等待上游）
        fixture.History.ProductionLogs.Add(new ProductionLog
        {
            DeviceId = station2.Id, DeviceName = station2.Name, ShiftName = "白班",
            Timestamp = start.AddMinutes(1), OkProduction = 0, NgProduction = 0,
        });
        fixture.History.ProductionLogs.Add(new ProductionLog
        {
            DeviceId = station2.Id, DeviceName = station2.Name, ShiftName = "白班",
            Timestamp = end.AddMinutes(-1), OkProduction = 300, NgProduction = 0,
        });
        fixture.History.StatusTransitions.Add(new StatusTransitionRecord
        {
            DeviceId = station2.Id, DeviceName = station2.Name, ShiftName = "白班",
            EventTime = start, PreviousState = 0, CurrentState = (int)DeviceStatus.Running,
        });
        fixture.History.StatusTransitions.Add(new StatusTransitionRecord
        {
            DeviceId = station2.Id, DeviceName = station2.Name, ShiftName = "白班",
            EventTime = start.AddHours(2), PreviousState = (int)DeviceStatus.Running, CurrentState = (int)DeviceStatus.Paused,
        });
        fixture.History.StatusTransitions.Add(new StatusTransitionRecord
        {
            DeviceId = station2.Id, DeviceName = station2.Name, ShiftName = "白班",
            EventTime = start.AddHours(3), PreviousState = (int)DeviceStatus.Paused, CurrentState = (int)DeviceStatus.Running,
        });

        var analyzer = new LineBottleneckAnalyzerService(fixture.Settings, fixture.Devices, fixture.History);
        var result = analyzer.Analyze(new LineBottleneckRequest(start, end));

        Assert.True(result.AllStationsMeetCycle);
        Assert.Equal(300, result.LineOutput);
        Assert.Equal(400.0, result.LineTargetOutput, 1);
        Assert.Equal("上料工位", result.TopLossStation?.DeviceName);
        Assert.Equal("上料工位", result.HighestRoiStation?.DeviceName);
        Assert.Equal("装配工位", result.MostWaitingUpstreamStation?.DeviceName);
        Assert.Equal(3600.0, result.MostWaitingUpstreamStation!.WaitingUpstreamSeconds, 1);
        Assert.True(result.BufferRecommended);
        Assert.NotEmpty(result.MissingDataNotices);

        var report = result.FormatReport();
        Assert.Contains("各工位运行期节拍均已达标，但整线产量未达标", report);
        Assert.Contains("上料工位", report);
        Assert.Contains("装配工位 等待上游最频繁", report);
        Assert.Contains("缓存区", report);
        Assert.Contains("数据完整性提示", report);
    }

    // ── 经济收益估算：268 × 3 × 26 = 20,904 元/月，且强调理论≠实际利润 ──

    [Fact]
    public void BenefitEstimate_SpecExample_268Times3Times26_Equals20904_WithPremises()
    {
        var opportunities = new[]
        {
            new ImprovementOpportunity("夹具报警", AssistantLossAnalysisVocabulary.ImprovementCategoryNamedAlarm, 210m, 0.50m, 105m),
            new ImprovementOpportunity("机器人等待", AssistantLossAnalysisVocabulary.ImprovementCategoryPaused, 115m, 0.40m, 46m),
            new ImprovementOpportunity("扫码失败", AssistantLossAnalysisVocabulary.ImprovementCategoryQuality, 90m, 0.70m, 63m),
            new ImprovementOpportunity("节拍偏慢", AssistantLossAnalysisVocabulary.ImprovementCategorySpeed, 180m, 0.30m, 54m),
        };
        Assert.Equal(268m, opportunities.Sum(item => item.DailyRecoverableOutput));

        var window = new LossWindow(Now.Date, Now.Date.AddDays(1), 1, "示例窗口", []);
        var ranking = new ImprovementRanking(window, opportunities, 595m, 268m, 3m, 26);
        var estimate = new BenefitEstimate(ranking, 3m, 26, 268m * 3m * 26m, true);

        Assert.Equal(20904m, estimate.MonthlyBenefit);
        var text = AssistantLossAnalysisVocabulary.FormatBenefit(estimate);
        Assert.Contains("预计每日可恢复产量合计 268 件", text);
        Assert.Contains("理论月度收益 = 268 件/日 × 3 元/件 × 26 天/月 = 20904 元/月（理论估算，非实际利润）", text);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseHeader, text);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseProfit, text);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseNotProfit, text);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseAllocation, text);
        Assert.DoesNotContain(AssistantLossAnalysisVocabulary.PremiseNoProfit, text);
        Assert.DoesNotContain(AssistantLossAnalysisVocabulary.PremiseNoProfitHint, text);
    }

    [Fact]
    public void EstimateBenefit_WithoutUnitProfit_OnlyEstimatesPhysicalRecovery()
    {
        using var fixture = new Fixture();
        fixture.SeedDay(22, 1, 1, 6000, 100, [("夹具伸出超时", 1)]);

        var estimate = fixture.Analyzer.EstimateBenefit(Now, "昨天", null, null, unitProfit: null);
        Assert.False(estimate.HasProfit);
        Assert.Null(estimate.MonthlyBenefit);
        Assert.Equal(490m, estimate.Ranking.TotalDailyRecoverableOutput);

        var text = fixture.Analyzer.FormatBenefit(estimate);
        Assert.Contains("未提供单件贡献利润，未估算经济收益", text);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseNoProfit, text);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseNoProfitTail, text);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseNoProfitHint, text);
        Assert.DoesNotContain("理论月度收益 =", text);
    }

    [Fact]
    public void EstimateBenefit_WithUnitProfitAndMonthDays_UsesCustomerInputs()
    {
        using var fixture = new Fixture();
        fixture.SeedDay(22, 1, 1, 6000, 100, [("夹具伸出超时", 1)]);

        var estimate = fixture.Analyzer.EstimateBenefit(Now, "昨天", null, null, unitProfit: 3m, monthDays: 30);
        Assert.True(estimate.HasProfit);
        Assert.Equal(30, estimate.MonthDays);
        Assert.Equal(490m * 3m * 30m, estimate.MonthlyBenefit);
        var text = fixture.Analyzer.FormatBenefit(estimate);
        Assert.Contains("理论月度收益 = 490 件/日 × 3 元/件 × 30 天/月 = 44100 元/月", text);
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseNotProfit, text);
    }

    // ── 工具目录、权限与 Broker 路由 ──

    [Fact]
    public void SixTools_AreRegisteredAsL0ReadOnly_ForAllRoles()
    {
        var names = new[]
        {
            AssistantActionPolicy.ToolAnalyzeCapacityLoss,
            AssistantActionPolicy.ToolAnalyzeQualityLoss,
            AssistantActionPolicy.ToolAnalyzeSpeedLoss,
            AssistantActionPolicy.ToolAnalyzeIdleLoss,
            AssistantActionPolicy.ToolRankImprovementOpportunities,
            AssistantActionPolicy.ToolEstimateImprovementBenefit,
        };
        foreach (var name in names)
        {
            Assert.Contains(AssistantToolCatalog.All, tool => tool.Name == name);
            Assert.Equal(AssistantActionLevel.L0, AssistantActionPolicy.Classify(name));
            Assert.True(AssistantActionPolicy.IsToolAvailable(name));
            Assert.False(AssistantActionPolicy.IsBusinessTool(name));
            Assert.Null(AssistantToolCatalog.RequiredRole(name));
            var decision = AssistantActionPolicy.DecideTool(name);
            Assert.True(decision.Allowed);
            Assert.False(decision.RequiresApproval);
        }
    }

    [Fact]
    public async Task Broker_RoutesSixTools_AndValidatesEstimateArguments()
    {
        using var fixture = new Fixture();
        fixture.SeedDay(22, 1, 1, 6000, 100, [("夹具伸出超时", 1)]);
        var broker = fixture.CreateBroker();
        const string args = "{\"period\":\"昨天\"}";

        var capacity = await broker.ExecuteAsync(AssistantActionPolicy.ToolAnalyzeCapacityLoss, args, Now, null, "产能损失", CancellationToken.None);
        var quality = await broker.ExecuteAsync(AssistantActionPolicy.ToolAnalyzeQualityLoss, args, Now, null, "质量损失", CancellationToken.None);
        var speed = await broker.ExecuteAsync(AssistantActionPolicy.ToolAnalyzeSpeedLoss, args, Now, null, "速度损失", CancellationToken.None);
        var idle = await broker.ExecuteAsync(AssistantActionPolicy.ToolAnalyzeIdleLoss, args, Now, null, "空闲损失", CancellationToken.None);
        var rank = await broker.ExecuteAsync(AssistantActionPolicy.ToolRankImprovementOpportunities, args, Now, null, "改善排名", CancellationToken.None);
        var benefit = await broker.ExecuteAsync(AssistantActionPolicy.ToolEstimateImprovementBenefit,
            "{\"period\":\"昨天\",\"unit_profit\":3,\"month_days\":26}", Now, null, "收益估算", CancellationToken.None);

        Assert.Contains("总产能损失 1200 件", capacity);
        Assert.Contains("质量损失", quality);
        Assert.Contains("速度损失 500 件", speed);
        Assert.Contains("空闲损失 600 件", idle);
        Assert.Contains("改善机会排名", rank);
        Assert.Contains("理论月度收益 = 490 件/日 × 3 元/件 × 26 天/月 = 38220 元/月", benefit);
        // 估算前提必须经 Broker 结果长度限制后仍然保留
        Assert.Contains(AssistantLossAnalysisVocabulary.PremiseNotProfit, benefit);

        var badProfit = await broker.ExecuteAsync(AssistantActionPolicy.ToolEstimateImprovementBenefit,
            "{\"unit_profit\":-1}", Now, null, "收益估算", CancellationToken.None);
        Assert.Equal(AssistantLossAnalysisVocabulary.InvalidUnitProfit, badProfit);
        var badDays = await broker.ExecuteAsync(AssistantActionPolicy.ToolEstimateImprovementBenefit,
            "{\"month_days\":0}", Now, null, "收益估算", CancellationToken.None);
        Assert.Equal(AssistantLossAnalysisVocabulary.InvalidMonthDays, badDays);
    }

    // ── 测试夹具 ──

    private sealed class Fixture : IDisposable
    {
        private readonly string _configDirectory;

        public Fixture()
        {
            _configDirectory = "KanbanLossTests_" + Guid.NewGuid().ToString("N");
            Settings = new AppSettings { ConfigDirectory = _configDirectory };
            History = new InMemoryHistoryService();
            Devices = new DeviceRepository(Settings);
            Device = new Device { Id = "dev-robot", Name = "ABB机器人工作站", MachineType = "IRB 6700", TargetCycle = 300 };
            OtherDevice = new Device { Id = "dev-press", Name = "冲压机1", MachineType = "JH21-160", TargetCycle = 300 };
            Devices.Devices.Add(Device);
            Analyzer = new ProductionLossAnalyzer(History, History, History, Devices, Settings);
        }

        public AppSettings Settings { get; }
        public InMemoryHistoryService History { get; }
        public DeviceRepository Devices { get; }
        public Device Device { get; }
        public Device OtherDevice { get; }
        public ProductionLossAnalyzer Analyzer { get; }

        /// <summary>在昨天铺出指定运行/报警/待机小时与 OK/NG 产量，状态切换覆盖整个 24 小时。</summary>
        public void SeedDay(
            double runHours, double alarmHours, double pausedHours,
            int ok, int ng,
            IReadOnlyList<(string Name, int Count)> alarms,
            Device? device = null)
        {
            device ??= Device;
            var from = Now.Date.AddDays(-1);
            var to = from.AddDays(1);

            // 窗口前一条状态切换保证起点为运行；随后每段起点写入进入该段的状态。
            History.StatusTransitions.Add(new StatusTransitionRecord
            {
                DeviceId = device.Id, DeviceName = device.Name,
                PreviousState = 0, CurrentState = (int)DeviceStatus.Running,
                EventTime = from.AddSeconds(-1), ShiftName = "白班",
            });
            void Enter(DateTime at, DeviceStatus state)
                => History.StatusTransitions.Add(new StatusTransitionRecord
                {
                    DeviceId = device.Id, DeviceName = device.Name,
                    PreviousState = (int)DeviceStatus.Running, CurrentState = (int)state,
                    EventTime = at, ShiftName = "白班",
                });
            var cursor = from;
            cursor = cursor.AddHours(runHours / 2);
            Enter(cursor, DeviceStatus.Alarm);          // 报警段起点
            cursor = cursor.AddHours(alarmHours);
            Enter(cursor, DeviceStatus.Paused);         // 待机段起点
            cursor = cursor.AddHours(pausedHours);
            if (cursor < to)
                Enter(cursor, DeviceStatus.Running);    // 恢复运行直到窗口结束

            // OK/NG 累计产量（同一班次实例，从 0 增长到 ok/ng）
            History.ProductionLogs.Add(new ProductionLog
            {
                DeviceId = device.Id, DeviceName = device.Name, ShiftName = "白班",
                OkProduction = 0, NgProduction = 0, Timestamp = from.AddMinutes(1),
            });
            History.ProductionLogs.Add(new ProductionLog
            {
                DeviceId = device.Id, DeviceName = device.Name, ShiftName = "白班",
                OkProduction = ok, NgProduction = ng, Timestamp = to.AddMinutes(-1),
            });
            // 保证窗口基线：窗口起点前末条为 0（上面 from.AddMinutes(1) 在窗口内，基线为 0 起点即可）

            foreach (var (name, count) in alarms)
            {
                for (var i = 0; i < count; i++)
                {
                    History.AlarmEvents.Add(new AlarmEventRecord
                    {
                        DeviceId = device.Id, DeviceName = device.Name,
                        AlarmId = "A-" + name + "-" + i, AlarmName = name, PlcAddress = "M100",
                        EventType = AlarmEventType.Triggered,
                        EventTime = from.AddHours(1 + i * 0.1), ShiftName = "白班",
                    });
                }
            }
        }

        public AssistantToolBroker CreateBroker()
            => new(new StubQueryEngine(), new StubFactSheet(), new RoleAuth(), lossAnalysis: Analyzer);

        public void Dispose()
        {
            var path = Path.Combine(AppSettings.DataRoot, _configDirectory);
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
    }

    private sealed class StubQueryEngine : IAssistantQueryEngine
    {
        public string Answer(DateTime now, string question, string? selectedDeviceName, CancellationToken cancellationToken) => "";
    }

    private sealed class StubFactSheet : IAssistantFactSheet
    {
        public string ReadSection(string kind, DateTime now, string? selectedDeviceName, string? periodText,
            string? deviceName, AssistantEvidenceStore? evidence = null) => "";
    }

    private sealed class RoleAuth : IAuthorizationService
    {
        public bool IsInRole(UserRole required) => true;
        public bool CanManageDevices => true;
        public bool CanManageSystem => true;
    }
}
