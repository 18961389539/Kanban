using System.IO;
using System.Net.Http;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>
/// P0-06 自动生成交接班报告验收测试：
/// 自动读取班次配置、跨天班次、每班仅生成一次正式报告、重启补生成、
/// 历史报告查看、本地保存与导出、大模型不可用时基础统计报告降级。
/// </summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class AssistantShiftReportTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 21, 0, 0);

    // ── 验收 1 & 2：自动读取现有班次配置、支持跨天班次 ──

    [Fact]
    public void GetCompletedShifts_ReadsExistingShiftConfig_IncludingCrossDayShifts()
    {
        using var fixture = new Fixture();
        var shifts = fixture.ShiftService.GetCompletedShifts(Now, lookbackDays: 2);

        Assert.Contains(shifts, item => item.Shift.Name == "白班"
            && item.Start == new DateTime(2026, 12, 20, 8, 0, 0)
            && item.End == new DateTime(2026, 12, 20, 20, 0, 0));
        var crossDay = Assert.Single(shifts, item => item.Shift.Name == "夜班"
            && item.Start == new DateTime(2026, 12, 19, 20, 0, 0));
        Assert.Equal(new DateTime(2026, 12, 20, 8, 0, 0), crossDay.End);
        Assert.DoesNotContain(shifts, item => item.End > Now);
    }

    [Fact]
    public async Task CrossDayShift_ReportUsesAbsoluteWindowAndPreviousShift()
    {
        using var fixture = new Fixture();
        fixture.AddShiftData(new DateTime(2026, 12, 19, 8, 0, 0), new DateTime(2026, 12, 19, 20, 0, 0), 3810, 30, "白班", alarmCount: 18, alarmMinutes: 42);
        fixture.AddShiftData(new DateTime(2026, 12, 19, 20, 0, 0), new DateTime(2026, 12, 20, 8, 0, 0), 3520, 50, "夜班", alarmCount: 36, alarmMinutes: 86);

        var crossDay = fixture.ShiftService.GetCompletedShifts(Now, lookbackDays: 2)
            .First(item => item.Start == new DateTime(2026, 12, 19, 20, 0, 0));
        var report = await fixture.ShiftService.GenerateAsync(crossDay);

        Assert.NotNull(report);
        Assert.Equal("夜班", report.ShiftName);
        Assert.Equal(new DateTime(2026, 12, 19, 20, 0, 0), report.PeriodStart);
        Assert.Equal(new DateTime(2026, 12, 20, 8, 0, 0), report.PeriodEnd);
        Assert.Equal(3570, report.Metrics.Output);
        Assert.Equal(3840, report.PreviousMetrics!.Output);
        Assert.Equal(36, report.Metrics.AlarmCount);
        Assert.Equal(86, report.Metrics.DowntimeMinutes);
        Assert.Contains("生产时间：2026-12-19 20:00—08:00", report.Content);
        Assert.Contains("-7.0%", report.Content);
    }

    // ── 验收 3：每个班次仅生成一次正式报告 ──

    [Fact]
    public async Task GenerateAsync_IsIdempotent_PerShiftInstance()
    {
        using var fixture = new Fixture();
        fixture.AddShiftData(new DateTime(2026, 12, 20, 8, 0, 0), new DateTime(2026, 12, 20, 20, 0, 0), 3520, 50, "白班");
        var instance = fixture.ShiftService.GetCompletedShifts(Now, lookbackDays: 1)
            .First(item => item.Start == new DateTime(2026, 12, 20, 8, 0, 0));

        var first = await fixture.ShiftService.GenerateAsync(instance);
        var second = await fixture.ShiftService.GenerateAsync(instance);
        await fixture.Scheduler.RunOnceAsync(Now);
        await fixture.Scheduler.RunOnceAsync(Now);

        Assert.NotNull(first);
        Assert.Equal(first.Key, second.Key);
        Assert.Equal(first.Content, second.Content);
        var stored = fixture.Repository.List(AssistantReportType.Shift, from: instance.Start, to: instance.End);
        Assert.Single(stored, item => item.Key == instance.Key);
        Assert.True(stored[0].IsOfficial);
    }

    // ── 验收 4：软件重启后能够补生成遗漏报告 ──

    [Fact]
    public async Task Scheduler_BackfillsMissedReports_AfterRestart()
    {
        using var fixture = new Fixture();
        var day1 = new DateTime(2026, 12, 19, 8, 0, 0);
        var day2 = new DateTime(2026, 12, 20, 8, 0, 0);
        fixture.AddShiftData(day1, day1.AddHours(12), 3000, 30, "白班");
        fixture.AddShiftData(day2, day2.AddHours(12), 3520, 50, "白班");

        // 模拟软件重启：仓储为空，调度器启动首轮即补生成
        await fixture.Scheduler.RunOnceAsync(Now);

        var reports = fixture.Repository.List(AssistantReportType.Shift, from: day1, to: Now);
        Assert.Contains(reports, item => item.PeriodStart == day1 && item.IsBackfill);
        Assert.Contains(reports, item => item.PeriodStart == day2 && item.IsBackfill);
        Assert.Contains(fixture.Repository.List(AssistantReportType.Daily), item => item.PeriodStart == new DateTime(2026, 12, 19));
        Assert.Contains(fixture.Repository.List(AssistantReportType.Daily), item => item.PeriodStart == new DateTime(2026, 12, 20));
    }

    [Fact]
    public async Task Scheduler_DoesNotGenerate_WhenDisabled()
    {
        using var fixture = new Fixture();
        fixture.AddShiftData(new DateTime(2026, 12, 20, 8, 0, 0), new DateTime(2026, 12, 20, 20, 0, 0), 3520, 50, "白班");
        fixture.Settings.EnableAssistantShiftReport = false;

        await fixture.Scheduler.RunOnceAsync(Now);

        Assert.Empty(fixture.Repository.List());
    }

    // ── 验收 5：支持查看历史报告（含日报/周报汇总） ──

    [Fact]
    public async Task DailyAndWeeklyReports_AggregateShiftReports_AndKeepHistory()
    {
        using var fixture = new Fixture();
        var day1 = new DateTime(2026, 12, 17, 8, 0, 0); // 周四
        var day2 = new DateTime(2026, 12, 18, 8, 0, 0); // 周五
        fixture.AddShiftData(day1, day1.AddHours(12), 3000, 30, "白班", alarmCount: 10, alarmMinutes: 30);
        fixture.AddShiftData(day2, day2.AddHours(12), 3200, 40, "白班", alarmCount: 12, alarmMinutes: 40);

        await fixture.Scheduler.RunOnceAsync(Now);

        var daily = fixture.DailyService.EnsureForDate(day1.Date);
        Assert.NotNull(daily);
        Assert.Equal(3030, daily.Metrics.Output);
        Assert.Equal(10, daily.Metrics.AlarmCount);
        Assert.Single(daily.SubReports);

        var weekly = fixture.WeeklyService.EnsureForWeek(day1.Date);
        Assert.NotNull(weekly);
        Assert.True(weekly.Metrics.Output >= 3030);
        Assert.NotEmpty(weekly.SubReports);
        Assert.Contains(AssistantShiftReportVocabulary.SectionDailySummary, weekly.Content);

        var history = fixture.Repository.List(from: day1, to: Now, limit: 50);
        Assert.Contains(history, item => item.Key == weekly.Key);
        var loadedDaily = fixture.Repository.GetByKey(daily.Key);
        Assert.NotNull(loadedDaily);
        Assert.Equal(daily.Key, loadedDaily.Key);
        Assert.Equal(daily.Content, loadedDaily.Content);
        Assert.Single(loadedDaily.SubReports);
    }

    // ── 验收 6：支持本地保存和导出 ──

    [Fact]
    public async Task Export_SavesMarkdownTxtAndCsvLocally()
    {
        using var fixture = new Fixture();
        var day = new DateTime(2026, 12, 20, 8, 0, 0);
        fixture.AddShiftData(day, day.AddHours(12), 3520, 50, "白班");
        var instance = fixture.ShiftService.GetCompletedShifts(Now, lookbackDays: 1)
            .First(item => item.Start == day);
        var report = await fixture.ShiftService.GenerateAsync(instance);
        Assert.NotNull(report);

        var md = fixture.Repository.Export(report, "md");
        var txt = fixture.Repository.Export(report, "txt");
        var csv = fixture.Repository.Export(report, "csv");

        Assert.True(File.Exists(md));
        Assert.True(File.Exists(txt));
        Assert.True(File.Exists(csv));
        Assert.Contains(AssistantShiftReportVocabulary.MetricHeaderLine, File.ReadAllText(md));
        Assert.Contains("3520", File.ReadAllText(csv));
        Assert.Contains(AssistantShiftReportVocabulary.FormatCsvHeader(), File.ReadAllText(csv));
        Assert.Equal(fixture.Repository.ExportDirectory, Path.GetDirectoryName(md));
    }

    // ── 验收 7：大模型不可用时仍能生成基础统计报告 ──

    [Fact]
    public async Task WithoutLlm_GeneratesBasicStatisticsReport()
    {
        using var fixture = new Fixture();
        fixture.AddShiftData(new DateTime(2026, 12, 20, 8, 0, 0), new DateTime(2026, 12, 20, 20, 0, 0),
            3520, 50, "白班", alarmCount: 16, alarmMinutes: 86, alarmName: "夹具报警");
        var instance = fixture.ShiftService.GetCompletedShifts(Now, lookbackDays: 1)
            .First(item => item.Start == new DateTime(2026, 12, 20, 8, 0, 0));

        var report = await fixture.ShiftService.GenerateAsync(instance);

        Assert.NotNull(report);
        Assert.False(report.UsedLlm);
        Assert.Contains(AssistantShiftReportVocabulary.GeneratedByRule, report.Content);
        Assert.Contains(AssistantShiftReportVocabulary.SectionIssues, report.Content);
        Assert.Contains(AssistantShiftReportVocabulary.SectionFocus, report.Content);
        Assert.Contains(AssistantShiftReportVocabulary.MetricOee, report.Content);
        Assert.Contains("设备03", report.Content);
        Assert.Contains("夹具报警", report.Content);
    }

    [Fact]
    public async Task WhenLlmThrows_FallsBackToBasicReport()
    {
        using var fixture = new Fixture(new ThrowingChatClient());
        fixture.Settings.AiModel.Enabled = true;
        fixture.Settings.AiModel.EndpointUrl = "http://127.0.0.1:1234/";
        fixture.AddShiftData(new DateTime(2026, 12, 20, 8, 0, 0), new DateTime(2026, 12, 20, 20, 0, 0), 3520, 50, "白班");
        var instance = fixture.ShiftService.GetCompletedShifts(Now, lookbackDays: 1)
            .First(item => item.Start == new DateTime(2026, 12, 20, 8, 0, 0));

        var report = await fixture.ShiftService.GenerateAsync(instance);

        Assert.NotNull(report);
        Assert.False(report.UsedLlm);
        Assert.Contains(AssistantShiftReportVocabulary.GeneratedByRule, report.Content);
    }

    [Fact]
    public async Task WhenLlmReturnsJson_EnrichesIssuesAndFocus()
    {
        using var fixture = new Fixture(new StubChatClient("{\"issues\":[\"AI 汇总问题\"],\"focus\":[\"AI 关注事项\"]}"));
        fixture.Settings.AiModel.Enabled = true;
        fixture.Settings.AiModel.EndpointUrl = "http://127.0.0.1:1234/";
        fixture.AddShiftData(new DateTime(2026, 12, 20, 8, 0, 0), new DateTime(2026, 12, 20, 20, 0, 0), 3520, 50, "白班");
        var instance = fixture.ShiftService.GetCompletedShifts(Now, lookbackDays: 1)
            .First(item => item.Start == new DateTime(2026, 12, 20, 8, 0, 0));

        var report = await fixture.ShiftService.GenerateAsync(instance);

        Assert.NotNull(report);
        Assert.True(report.UsedLlm);
        Assert.Contains("AI 汇总问题", report.Content);
        Assert.Contains("AI 关注事项", report.Content);
        Assert.Contains(AssistantShiftReportVocabulary.GeneratedByLlm, report.Content);
    }

    // ── AI 助手工具：查看与导出历史报告 ──

    [Fact]
    public async Task AssistantTools_QueryAndExportShiftReport()
    {
        using var fixture = new Fixture();
        var day = new DateTime(2026, 12, 20, 8, 0, 0);
        fixture.AddShiftData(day, day.AddHours(12), 3520, 50, "白班");
        var instance = fixture.ShiftService.GetCompletedShifts(Now, lookbackDays: 1)
            .First(item => item.Start == day);
        await fixture.ShiftService.GenerateAsync(instance);

        var broker = new AssistantToolBroker(null!, null!, new StubAuthorization(), reports: fixture.Repository);
        var query = broker.Execute(AssistantActionPolicy.ToolQueryShiftReport, "{\"period\":\"最新\"}",
            Now, null, "查看交接班报告", CancellationToken.None);
        var exported = broker.Execute(AssistantActionPolicy.ToolExportShiftReport, "{\"format\":\"csv\"}",
            Now, null, "导出交接班报告", CancellationToken.None);

        Assert.Contains("白班生产交接报告", query);
        Assert.Contains(".csv", exported);
        Assert.Contains(AssistantToolCatalog.All, tool => tool.Name == AssistantActionPolicy.ToolQueryShiftReport);
        Assert.Equal(AssistantActionLevel.L1, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolExportShiftReport));
    }

    // ── 报告格式与指标变化 ──

    [Fact]
    public void FormatReport_MatchesHandoverExampleStructure()
    {
        var report = new AssistantShiftReport
        {
            Key = "SHIFT-test",
            Type = AssistantReportType.Shift,
            ShiftName = "白班",
            PeriodStart = new DateTime(2026, 12, 20, 8, 0, 0),
            PeriodEnd = new DateTime(2026, 12, 20, 20, 0, 0),
            GeneratedAt = Now,
            Metrics = new AssistantReportMetrics { Output = 3520, PassRate = 0.986, Oee = 0.762, DowntimeMinutes = 86, AlarmCount = 36 },
            PreviousMetrics = new AssistantReportMetrics { Output = 3810, PassRate = 0.992, Oee = 0.835, DowntimeMinutes = 42, AlarmCount = 18 },
            Issues = ["设备03夹具报警发生16次。"],
            FocusPoints = ["设备03夹具问题尚未确认解决。"],
        };

        var text = AssistantShiftReportVocabulary.FormatReport(report);

        Assert.Contains("白班生产交接报告", text);
        Assert.Contains("生产时间：2026-12-20 08:00—20:00", text);
        Assert.Contains("指标\t本班\t上一班\t变化", text);
        Assert.Contains("-7.6%", text);
        Assert.Contains("-0.6个百分点", text);
        Assert.Contains("-7.3个百分点", text);
        Assert.Contains("+44分钟", text);
        Assert.Contains("+18次", text);
        Assert.Contains("1. 设备03夹具报警发生16次。", text);
        Assert.Contains("- 设备03夹具问题尚未确认解决。", text);
    }

    [Fact]
    public void TryParseNarrative_RejectsInvalidLlmOutput()
    {
        Assert.False(AssistantShiftReportService.TryParseNarrative("抱歉，我无法回答", out _, out _));
        Assert.False(AssistantShiftReportService.TryParseNarrative("{\"issues\":[]}", out _, out _));
        Assert.True(AssistantShiftReportService.TryParseNarrative("```json\n{\"issues\":[\"a\"],\"focus\":[\"b\"]}\n```", out var issues, out var focus));
        Assert.Equal(["a"], issues);
        Assert.Equal(["b"], focus);
    }

    // ── 测试夹具 ──

    private sealed class Fixture : IDisposable
    {
        private readonly string _configDirectory = "KanbanShiftReportTests_" + Guid.NewGuid().ToString("N");

        public Fixture(ILocalLlamaChatClient? chat = null)
        {
            Settings = new AppSettings { ConfigDirectory = _configDirectory };
            Settings.Shifts.Clear();
            Settings.Shifts.Add(new ShiftConfig { Name = "白班", StartTime = new TimeSpan(8, 0, 0), EndTime = new TimeSpan(20, 0, 0) });
            Settings.Shifts.Add(new ShiftConfig { Name = "夜班", StartTime = new TimeSpan(20, 0, 0), EndTime = new TimeSpan(8, 0, 0) });
            Memory = new InMemoryHistoryService();
            Devices = new DeviceRepository(Settings);
            Device = new Device { Id = "dev-1", Name = "设备03", TargetCycle = 300, MachineType = "RobotCell" };
            Devices.Devices.Add(Device);
            WorkOrders = new WorkOrderRepository(new DatabaseProvider(Settings), TestMapper.Instance);
            Repository = new AssistantReportRepository(Settings);
            ShiftService = new AssistantShiftReportService(Settings, Devices, Memory, Repository, WorkOrders, chat);
            DailyService = new AssistantDailyReportService(Repository);
            WeeklyService = new AssistantWeeklyReportService(Repository);
            Scheduler = new AssistantReportScheduler(Settings, ShiftService, DailyService, WeeklyService, Repository);
        }

        public AppSettings Settings { get; }
        public InMemoryHistoryService Memory { get; }
        public DeviceRepository Devices { get; }
        public Device Device { get; }
        public WorkOrderRepository WorkOrders { get; }
        public AssistantReportRepository Repository { get; }
        public AssistantShiftReportService ShiftService { get; }
        public AssistantDailyReportService DailyService { get; }
        public AssistantWeeklyReportService WeeklyService { get; }
        public AssistantReportScheduler Scheduler { get; }

        public void AddShiftData(
            DateTime start, DateTime end, int ok, int ng, string shiftName,
            int alarmCount = 0, double alarmMinutes = 0, string alarmName = "夹具报警")
        {
            Memory.ProductionLogs.Add(new ProductionLog
            {
                DeviceId = Device.Id, DeviceName = Device.Name, ShiftName = shiftName,
                Timestamp = start.AddMinutes(1), OkProduction = 0, NgProduction = 0,
            });
            Memory.ProductionLogs.Add(new ProductionLog
            {
                DeviceId = Device.Id, DeviceName = Device.Name, ShiftName = shiftName,
                Timestamp = end.AddMinutes(-1), OkProduction = ok, NgProduction = ng,
            });

            var duration = end - start;
            var alarmStart = end.AddMinutes(-Math.Min(alarmMinutes, duration.TotalMinutes));
            Memory.StatusTransitions.Add(new StatusTransitionRecord
            {
                DeviceId = Device.Id, DeviceName = Device.Name, ShiftName = shiftName,
                EventTime = start, PreviousState = 0, CurrentState = (int)DeviceStatus.Running,
            });
            if (alarmMinutes > 0)
            {
                Memory.StatusTransitions.Add(new StatusTransitionRecord
                {
                    DeviceId = Device.Id, DeviceName = Device.Name, ShiftName = shiftName,
                    EventTime = alarmStart, PreviousState = (int)DeviceStatus.Running, CurrentState = (int)DeviceStatus.Alarm,
                });
                Memory.StatusTransitions.Add(new StatusTransitionRecord
                {
                    DeviceId = Device.Id, DeviceName = Device.Name, ShiftName = shiftName,
                    EventTime = end, PreviousState = (int)DeviceStatus.Alarm, CurrentState = (int)DeviceStatus.Running,
                });
            }

            for (var i = 0; i < alarmCount; i++)
            {
                Memory.AlarmEvents.Add(new AlarmEventRecord
                {
                    DeviceId = Device.Id, DeviceName = Device.Name, ShiftName = shiftName,
                    AlarmId = "AL-01", AlarmName = alarmName,
                    EventType = AlarmEventType.Triggered,
                    EventTime = start.AddMinutes(5 + i),
                });
            }
        }

        public void Dispose()
        {
            Scheduler.Dispose();
            var dir = Path.Combine(AppSettings.DataRoot, _configDirectory);
            if (Directory.Exists(dir))
            {
                try { Directory.Delete(dir, recursive: true); }
                catch (IOException) { }
            }
        }
    }

    private sealed class StubAuthorization : IAuthorizationService
    {
        public bool IsInRole(UserRole required) => false;
        public bool CanManageDevices => false;
        public bool CanManageSystem => false;
    }

    private sealed class StubChatClient(string reply) : ILocalLlamaChatClient
    {
        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => Task.FromResult(reply);

        public IAsyncEnumerable<string> StreamAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint, IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools, bool allowTools, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class ThrowingChatClient : ILocalLlamaChatClient
    {
        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => throw new HttpRequestException("LLM unavailable");

        public IAsyncEnumerable<string> StreamAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint, IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools, bool allowTools, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    // ── 多设备 OEE 计算验收测试 ──

    [Fact]
    public void ComputeWindow_TwoFullLoadParallelDevices_Calculates100PercentOee()
    {
        using var fixture = new Fixture();
        var deviceB = new Device { Id = "dev-b", Name = "设备B", TargetCycle = 100 };
        fixture.Devices.Devices.Add(deviceB);
        fixture.Device.TargetCycle = 100;

        var start = new DateTime(2026, 12, 20, 8, 0, 0);
        var end = start.AddHours(1);
        AddDeviceWindow(fixture, fixture.Device, start, end, ok: 100, ng: 0, alarmMinutes: 0, "白班");
        AddDeviceWindow(fixture, deviceB, start, end, ok: 100, ng: 0, alarmMinutes: 0, "白班");

        var stats = fixture.ShiftService.ComputeWindow(start, end);

        Assert.Equal(200, stats.Metrics.Output);
        Assert.Equal(200.0, stats.Metrics.IdealOutput, 6);
        Assert.Equal(1.0, stats.Metrics.PassRate, 6);
        Assert.Equal(1.0, stats.Metrics.Oee, 6);
    }

    [Fact]
    public void ComputeWindow_SwappingDeviceOrder_ProducesIdenticalMetrics()
    {
        using var fixture1 = new Fixture();
        using var fixture2 = new Fixture();
        var a1 = fixture1.Device;
        a1.TargetCycle = 100;
        var b1 = new Device { Id = "dev-b", Name = "设备B", TargetCycle = 200 };
        fixture1.Devices.Devices.Add(b1);

        fixture2.Devices.Devices.Remove(fixture2.Device);
        var b2 = new Device { Id = "dev-b", Name = "设备B", TargetCycle = 200 };
        var a2 = new Device { Id = a1.Id, Name = a1.Name, TargetCycle = 100 };
        fixture2.Devices.Devices.Add(b2);
        fixture2.Devices.Devices.Add(a2);

        var start = new DateTime(2026, 12, 20, 8, 0, 0);
        var end = start.AddHours(2);
        AddDeviceWindow(fixture1, a1, start, end, ok: 180, ng: 20, alarmMinutes: 15, "白班");
        AddDeviceWindow(fixture1, b1, start, end, ok: 300, ng: 10, alarmMinutes: 30, "白班");
        AddDeviceWindow(fixture2, b2, start, end, ok: 300, ng: 10, alarmMinutes: 30, "白班");
        AddDeviceWindow(fixture2, a2, start, end, ok: 180, ng: 20, alarmMinutes: 15, "白班");

        var s1 = fixture1.ShiftService.ComputeWindow(start, end);
        var s2 = fixture2.ShiftService.ComputeWindow(start, end);

        Assert.Equal(s1.Metrics.Output, s2.Metrics.Output);
        Assert.Equal(s1.Metrics.IdealOutput, s2.Metrics.IdealOutput, 9);
        Assert.Equal(s1.Metrics.PassRate, s2.Metrics.PassRate, 9);
        Assert.Equal(s1.Metrics.Oee, s2.Metrics.Oee, 9);
    }

    [Fact]
    public void ComputeWindow_SerialTopology_UsesSerialProductionAccounting()
    {
        using var fixture = new Fixture();
        fixture.Settings.LineTopology = Kanban.Analysis.ProductionLineTopology.Serial;
        fixture.Device.TargetCycle = 100;
        var station2 = new Device { Id = "dev-b", Name = "工位2", TargetCycle = 100 };
        fixture.Devices.Devices.Add(station2);

        var start = new DateTime(2026, 12, 20, 8, 0, 0);
        var end = start.AddHours(1);
        AddDeviceWindow(fixture, fixture.Device, start, end, ok: 100, ng: 0, alarmMinutes: 0, "白班");
        AddDeviceWindow(fixture, station2, start, end, ok: 98, ng: 2, alarmMinutes: 0, "白班");

        var stats = fixture.ShiftService.ComputeWindow(start, end);

        Assert.Equal(98, stats.Metrics.OkCount);
        Assert.Equal(2, stats.Metrics.NgCount);
        Assert.Equal(100, stats.Metrics.Output);
        Assert.Equal(100.0, stats.Metrics.IdealOutput, 6);
        Assert.Equal(0.98, stats.Metrics.Oee, 6);
    }

    [Fact]
    public void DailyAggregator_SplitTimeRangeAndReaggregate_MatchesFullWindowWithin01PercentagePoint()
    {
        using var fixture = new Fixture();
        fixture.Device.TargetCycle = 100;
        var deviceB = new Device { Id = "dev-b", Name = "设备B", TargetCycle = 150 };
        fixture.Devices.Devices.Add(deviceB);

        var t0 = new DateTime(2026, 12, 20, 8, 0, 0);
        var t1 = new DateTime(2026, 12, 20, 12, 0, 0);
        var t2 = new DateTime(2026, 12, 20, 16, 0, 0);

        // 第一段 [t0, t1]: 无报警满负荷
        AddDeviceWindow(fixture, fixture.Device, t0, t1, ok: 400, ng: 0, alarmMinutes: 0, "白班");
        AddDeviceWindow(fixture, deviceB, t0, t1, ok: 600, ng: 0, alarmMinutes: 0, "白班");

        // 第二段 [t1, t2]: 有报警和不良
        AddDeviceWindow(fixture, fixture.Device, t1, t2, ok: 280, ng: 20, alarmMinutes: 60, "夜班");
        AddDeviceWindow(fixture, deviceB, t1, t2, ok: 400, ng: 20, alarmMinutes: 30, "夜班");

        var part1 = fixture.ShiftService.ComputeWindow(t0, t1).Metrics;
        var part2 = fixture.ShiftService.ComputeWindow(t1, t2).Metrics;
        var aggregated = AssistantReportAggregator.Aggregate([part1, part2]);
        var full = fixture.ShiftService.ComputeWindow(t0, t2).Metrics;

        var diffPercentagePoints = Math.Abs(aggregated.Oee - full.Oee) * 100.0;
        Assert.True(diffPercentagePoints <= 0.1, $"Split-and-reaggregate OEE diff was {diffPercentagePoints:F4}pp");
    }

    private static void AddDeviceWindow(
        Fixture fixture,
        Device device,
        DateTime start,
        DateTime end,
        int ok,
        int ng,
        double alarmMinutes,
        string shiftName)
    {
        fixture.Memory.ProductionLogs.Add(new ProductionLog
        {
            DeviceId = device.Id, DeviceName = device.Name, ShiftName = shiftName,
            Timestamp = start.AddMinutes(1), OkProduction = 0, NgProduction = 0,
        });
        fixture.Memory.ProductionLogs.Add(new ProductionLog
        {
            DeviceId = device.Id, DeviceName = device.Name, ShiftName = shiftName,
            Timestamp = end.AddMinutes(-1), OkProduction = ok, NgProduction = ng,
        });
        fixture.Memory.StatusTransitions.Add(new StatusTransitionRecord
        {
            DeviceId = device.Id, DeviceName = device.Name, ShiftName = shiftName,
            EventTime = start, PreviousState = 0, CurrentState = (int)DeviceStatus.Running,
        });
        if (alarmMinutes > 0)
        {
            var alarmStart = end.AddMinutes(-alarmMinutes);
            fixture.Memory.StatusTransitions.Add(new StatusTransitionRecord
            {
                DeviceId = device.Id, DeviceName = device.Name, ShiftName = shiftName,
                EventTime = alarmStart, PreviousState = (int)DeviceStatus.Running, CurrentState = (int)DeviceStatus.Alarm,
            });
            fixture.Memory.StatusTransitions.Add(new StatusTransitionRecord
            {
                DeviceId = device.Id, DeviceName = device.Name, ShiftName = shiftName,
                EventTime = end, PreviousState = (int)DeviceStatus.Alarm, CurrentState = (int)DeviceStatus.Running,
            });
        }
    }
}
