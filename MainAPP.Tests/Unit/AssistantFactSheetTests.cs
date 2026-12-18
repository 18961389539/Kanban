using Xunit;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using LicenseManager.Models;
using MainAPP.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public class AssistantFactSheetTests
{
    [Fact]
    public void Prompt_LeavesTheQuestionToTheModel()
    {
        Assert.Equal("你是这块生产看板的问答助手。需要数据时自己调用工具。", AssistantPrompt.System);
        Assert.DoesNotContain("不要写 PLC", AssistantPrompt.System, StringComparison.Ordinal);
        Assert.DoesNotContain("已经算好", AssistantPrompt.System, StringComparison.Ordinal);

        var text = Assert.Single(AssistantPrompt.History([], "今天约生产了几个产品")).Content;
        Assert.Equal("问题：今天约生产了几个产品", text);
        Assert.DoesNotContain("报警中心", text, StringComparison.Ordinal);
        Assert.DoesNotContain("注塑机A1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Tools_IncludeOeeAndDowntimeForEveryRole()
    {
        foreach (var role in new[] { UserRole.Operator, UserRole.Engineer, UserRole.Admin })
        {
            var names = AssistantToolCatalog.ForRole(role).Select(tool => tool.Name).ToList();
            Assert.Contains("query_oee", names);
            Assert.Contains("query_downtime", names);
        }
    }

    [Fact]
    public void ReadSection_QueryOee_MatchesHistoryQueryFormula()
    {
        var now = DateTime.Now;
        var day = now.Date.AddDays(-1);
        var history = new InMemoryHistoryService();
        // 昨天：运行 8 小时（8 点起报警 8 小时，16 点起待机 8 小时）
        history.StatusTransitions.AddRange(
        [
            Transition("d1", DeviceStatus.Running, day.AddMinutes(-10)),
            Transition("d1", DeviceStatus.Alarm, day.AddHours(8)),
            Transition("d1", DeviceStatus.Paused, day.AddHours(16)),
        ]);
        // 产量：8 小时运行做出合格 240、不良 60；目标产能 100 件/小时 → 性能率 37.5%
        history.ProductionLogs.AddRange(
        [
            Log("d1", 0, 0, day),
            Log("d1", 240, 60, day.AddHours(8)),
        ]);
        var sheet = CreateSheet(history, targetCycle: 100);

        var text = sheet.ReadSection("query_oee", now, null, "昨天", null);

        // 良品率 80% × 性能率 37.5% × 开动率 50% = 15%
        Assert.Contains("综合 OEE 15.0%", text, StringComparison.Ordinal);
        Assert.Contains("良品率 80.0%", text, StringComparison.Ordinal);
        Assert.Contains("性能率 37.5%", text, StringComparison.Ordinal);
        Assert.Contains("开动率 50.0%", text, StringComparison.Ordinal);
        Assert.Contains("合格 240 件", text, StringComparison.Ordinal);
        Assert.Contains("不良 60 件", text, StringComparison.Ordinal);
        Assert.Contains("运行 8.0 小时", text, StringComparison.Ordinal);
        Assert.Contains("报警 8.0 小时", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadSection_QueryDowntime_SumsAlarmAndPausedAndFindsLongestAlarm()
    {
        var now = DateTime.Now;
        var day = now.Date.AddDays(-1);
        var history = new InMemoryHistoryService();
        // 昨天：运行 12 小时（0-8、12-16），报警 4 小时（8-12），待机 8 小时（16-24）→ 停机 12 小时
        history.StatusTransitions.AddRange(
        [
            Transition("d1", DeviceStatus.Running, day.AddMinutes(-10)),
            Transition("d1", DeviceStatus.Alarm, day.AddHours(8)),
            Transition("d1", DeviceStatus.Running, day.AddHours(12)),
            Transition("d1", DeviceStatus.Paused, day.AddHours(16)),
        ]);
        // 报警：温度过高 8-10 点共 2 小时；缺料 20 点起未恢复，算到 24 点共 4 小时
        history.AlarmEvents.AddRange(
        [
            Alarm("d1", "a1", "温度过高", AlarmEventType.Triggered, day.AddHours(8)),
            Alarm("d1", "a1", "温度过高", AlarmEventType.Recovered, day.AddHours(10)),
            Alarm("d1", "a2", "缺料", AlarmEventType.Triggered, day.AddHours(20)),
        ]);
        var sheet = CreateSheet(history, targetCycle: 100);

        var text = sheet.ReadSection("query_downtime", now, null, "昨天", null);

        Assert.Contains("停机 12.0 小时（报警 4.0 小时，待机 8.0 小时）", text, StringComparison.Ordinal);
        Assert.Contains("运行 12.0 小时", text, StringComparison.Ordinal);
        Assert.Contains("离线 0.0 小时", text, StringComparison.Ordinal);
        Assert.Contains("缺料，累计 4.0 小时", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadSection_ListConfig_ReturnsSettingsShiftsThresholdsAndHidesKey()
    {
        var settings = new AppSettings
        {
            PollingIntervalMs = 300,
            AppTitle = "测试看板",
            EnableAutomaticDailyReport = true,
            RunMode = KanbanRunMode.Viewer,
            DataMode = KanbanDataMode.Remote,
        };
        settings.AiModel.Enabled = true;
        settings.AiModel.EndpointUrl = "https://example.test/v1";
        settings.AiModel.ModelName = "qwen-test";
        settings.AiModel.ApiKey = "test-secret-key-12345";
        settings.Shifts.Clear();
        settings.Shifts.Add(new ShiftConfig { Name = "白班", StartTime = new TimeSpan(8, 0, 0), EndTime = new TimeSpan(20, 0, 0) });
        settings.Shifts.Add(new ShiftConfig { Name = "夜班", StartTime = new TimeSpan(20, 0, 0), EndTime = TimeSpan.FromHours(24) });
        var sheet = new AssistantFactSheet(
            null!, null!, null!, null!, null!,
            new DeviceRepository(settings),
            null!,
            settings,
            NullLogger<AssistantFactSheet>.Instance);

        var text = sheet.ReadSection("list_config", DateTime.Now, null, null, null);

        Assert.Contains("轮询间隔 300 毫秒", text, StringComparison.Ordinal);
        Assert.Contains("测试看板", text, StringComparison.Ordinal);
        Assert.Contains("展示模式", text, StringComparison.Ordinal);
        Assert.Contains("远程采集模式", text, StringComparison.Ordinal);
        Assert.Contains("白班 08:00 至 20:00", text, StringComparison.Ordinal);
        Assert.Contains("夜班 20:00 至 24:00", text, StringComparison.Ordinal);
        Assert.Contains("综合 OEE 85.0% 绿", text, StringComparison.Ordinal);
        Assert.Contains("qwen-test", text, StringComparison.Ordinal);
        Assert.Contains("密钥已配置", text, StringComparison.Ordinal);
        Assert.DoesNotContain("test-secret-key-12345", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LicenseStatus.Active, null, null, "已激活，永久授权")]
    [InlineData(LicenseStatus.Active, "2027-01-31", null, "已激活，到期 2027-01-31")]
    [InlineData(LicenseStatus.Trial, null, 12, "试用中，剩余 12 天")]
    [InlineData(LicenseStatus.TrialExpired, null, null, "试用已过期，未激活")]
    [InlineData(LicenseStatus.TrialManipulated, null, null, "试用失效（检测到时间回拨），未激活")]
    [InlineData(LicenseStatus.Expired, "2026-01-31", null, "已激活但已过期（到期 2026-01-31）")]
    [InlineData(LicenseStatus.MachineMismatch, null, null, "激活码与本机机器码不匹配")]
    [InlineData(LicenseStatus.Unlicensed, null, null, "未激活")]
    public void LicenseStatusText_MapsStatusAndShowsMachineCode(
        LicenseStatus status, string? expireDate, int? remainingDays, string expected)
    {
        var license = status == LicenseStatus.Active || status == LicenseStatus.Expired
            ? new LicenseInfo { ExpireDate = expireDate == null ? null : DateTime.Parse(expireDate, System.Globalization.CultureInfo.InvariantCulture).ToUniversalTime() }
            : null;

        var text = AssistantFactSheet.LicenseStatusText(status, license, "ABCD1234", remainingDays);

        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Contains("机器码 ABCD1234", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadSection_ListDeviceConfig_ReturnsDeviceAndPlcConnection()
    {
        var settings = new AppSettings();
        var devices = new DeviceRepository(settings);
        devices.Devices.Add(new Device
        {
            Id = "d1",
            Name = "注塑机A1",
            MachineType = "扫地机",
            TargetCycle = 120,
            RecipeAddress = "D100",
            ProductionResetAddress = "M100",
        });
        var sheet = new AssistantFactSheet(
            null!, null!, null!, null!, null!,
            devices,
            null!,
            settings,
            NullLogger<AssistantFactSheet>.Instance);

        var text = sheet.ReadSection("list_device_config", DateTime.Now, null, null, null);

        Assert.Contains("注塑机A1：机型 扫地机", text, StringComparison.Ordinal);
        Assert.Contains("目标产能 120 件/小时", text, StringComparison.Ordinal);
        Assert.Contains("复位地址 M100", text, StringComparison.Ordinal);
        Assert.Contains("配方地址 D100", text, StringComparison.Ordinal);
        Assert.Contains("PLC 连接", text, StringComparison.Ordinal);
        Assert.Contains("三菱", text, StringComparison.Ordinal);
        Assert.Contains("127.0.0.1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadSection_ListRecipes_FiltersByDeviceMachineTypeAndShowsParams()
    {
        var settings = new AppSettings();
        var devices = new DeviceRepository(settings);
        devices.Devices.Add(new Device { Id = "d1", Name = "注塑机A1", MachineType = "扫地机" });
        var recipes = new RecipeStore(settings);
        var general = new Recipe { Id = "r1", Name = "通用配方", MachineType = "" };
        general.Items.Add(new RecipeItem { ParamName = "压力", Value = "5", Unit = "MPa", Min = 1, Max = 10 });
        var specific = new Recipe { Id = "r2", Name = "扫地机配方", MachineType = "扫地机" };
        specific.Items.Add(new RecipeItem { ParamName = "转速", Value = "3000", Unit = "转/分" });
        recipes.Recipes.Add(general);
        recipes.Recipes.Add(specific);
        recipes.Recipes.Add(new Recipe { Id = "r3", Name = "其他机型配方", MachineType = "码垛机" });
        var sheet = new AssistantFactSheet(
            null!, null!, null!, null!, null!,
            devices,
            null!,
            settings,
            NullLogger<AssistantFactSheet>.Instance,
            recipes: recipes);

        var all = sheet.ReadSection("list_recipes", DateTime.Now, null, null, null);
        Assert.Contains("配方库共 3 个", all, StringComparison.Ordinal);
        Assert.Contains("压力=5 MPa，范围 1~10", all, StringComparison.Ordinal);
        Assert.Contains("转速=3000 转/分", all, StringComparison.Ordinal);

        var single = sheet.ReadSection("list_recipes", DateTime.Now, null, null, "注塑机A1");
        Assert.Contains("配方库共 2 个", single, StringComparison.Ordinal);
        Assert.Contains("通用配方", single, StringComparison.Ordinal);
        Assert.Contains("扫地机配方", single, StringComparison.Ordinal);
        Assert.DoesNotContain("其他机型配方", single, StringComparison.Ordinal);
    }

    private static AssistantFactSheet CreateSheet(InMemoryHistoryService history, int targetCycle)
    {
        var settings = new AppSettings();
        var devices = new DeviceRepository(settings);
        devices.Devices.Add(new Device { Id = "d1", Name = "注塑机A1", TargetCycle = targetCycle });
        return new AssistantFactSheet(
            history,
            history,
            new InMemoryActiveAlarmStateService(),
            history,
            null!,
            devices,
            null!,
            settings,
            NullLogger<AssistantFactSheet>.Instance);
    }

    private static StatusTransitionRecord Transition(string deviceId, DeviceStatus state, DateTime time)
        => new()
        {
            DeviceId = deviceId,
            DeviceName = "注塑机A1",
            PreviousState = (int)(state == DeviceStatus.Running ? DeviceStatus.Alarm : DeviceStatus.Running),
            CurrentState = (int)state,
            EventTime = time,
            ShiftName = "白班",
        };

    private static ProductionLog Log(string deviceId, int ok, int ng, DateTime time)
        => new()
        {
            DeviceId = deviceId,
            DeviceName = "注塑机A1",
            ShiftName = "白班",
            OkProduction = ok,
            NgProduction = ng,
            Timestamp = time,
        };

    private static AlarmEventRecord Alarm(
        string deviceId,
        string alarmId,
        string alarmName,
        AlarmEventType eventType,
        DateTime time)
        => new()
        {
            DeviceId = deviceId,
            DeviceName = "注塑机A1",
            AlarmId = alarmId,
            AlarmName = alarmName,
            EventType = eventType,
            EventTime = time,
            ShiftName = "白班",
        };
}
