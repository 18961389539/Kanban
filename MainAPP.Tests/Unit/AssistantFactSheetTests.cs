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

    // ──────────────────────────── list_work_orders 延期预测（P1-04） ────────────────────────────

    /// <summary>
    /// 示例场景直播 + 历史回放联合断言：
    /// d1 进行中工单（5000 件目标、已完成 3820、最近 30 分钟速度 320、停机比例 0.25）→ 延期 41 分钟；
    /// d2 今天已完成工单（06:00–10:00）→ 75% checkpoint 09:00 重跑预测，误差 +60 分钟未命中。
    /// 使用过去的固定日期，避免 OeeCalculator 的 DateTime.Now 截断；班次清空使剩余班时判定不介入。
    /// </summary>
    [Fact]
    public void ReadSection_ListWorkOrders_PredictsDelayAndReplaysCompletedOrders()
    {
        var now = new DateTime(2026, 3, 10, 17, 0, 0);
        var day = now.Date;
        var settings = new AppSettings();
        settings.Shifts.Clear();
        var history = new InMemoryHistoryService();

        var d1 = new Device { Id = "d1", Name = "注塑机A1", TargetCycle = 400 };
        var d1Runtime = new DeviceRuntime(d1) { StatusWord = (int)DeviceStatus.Running };
        var d2 = new Device { Id = "d2", Name = "注塑机A2", TargetCycle = 300 };

        var orders = new WorkOrderRepository(null!, null!);
        orders.WorkOrders.Add(new WorkOrder
        {
            OrderNo = "WO-20260310-003",
            ProductName = "扫地机外壳",
            DeviceId = "d1",
            DeviceName = "注塑机A1",
            TargetQuantity = 5000,
            PlannedEnd = day.AddHours(20),
            Status = WorkOrderStatus.Running,
            StartedAt = day.AddHours(9),
        });
        orders.WorkOrders.Add(new WorkOrder
        {
            OrderNo = "WO-20260310-002",
            ProductName = "拖布组件",
            DeviceId = "d2",
            DeviceName = "注塑机A2",
            TargetQuantity = 1000,
            Status = WorkOrderStatus.Completed,
            StartedAt = day.AddHours(6),
            CompletedAt = day.AddHours(10),
            CompletedOkCount = 1000,
            CompletedNgCount = 0,
        });

        // d1 白班累计日志：09:00 开工 (0,0) → 17:00 (3820,0)；16:00→17:00 差分 320 件、跨度 1 小时 → 速度 320
        history.ProductionLogs.AddRange(
        [
            Log("d1", 0, 0, day.AddHours(9)),
            Log("d1", 3500, 0, day.AddHours(16)),
            Log("d1", 3500, 0, day.AddHours(16).AddMinutes(30)),
            Log("d1", 3820, 0, day.AddHours(17)),
            // d2（回放工单）：06:00 (0,0) → 09:00 (600,0) → 10:00 (1000,0)
            Log("d2", 0, 0, day.AddHours(6)),
            Log("d2", 600, 0, day.AddHours(9)),
            Log("d2", 1000, 0, day.AddHours(10)),
        ]);
        // d1 状态转换：08:00 运行 → 14:00 报警 → 16:00 运行；[09:00, 17:00] 内停机 2 小时 / 8 小时 = 0.25
        history.StatusTransitions.AddRange(
        [
            Transition("d1", DeviceStatus.Running, day.AddHours(8)),
            Transition("d1", DeviceStatus.Alarm, day.AddHours(14)),
            Transition("d1", DeviceStatus.Running, day.AddHours(16)),
        ]);

        var sheet = CreateOrderSheet(history, orders, settings, (d1, d1Runtime), (d2, null));
        var text = sheet.ReadSection("list_work_orders", now, null, null, null);

        // 进度行片段：窗口差分 + 完成率
        Assert.Contains("进行中工单 WO-20260310-003，注塑机A1，产品 扫地机外壳，目标 5000 件", text, StringComparison.Ordinal);
        Assert.Contains("从 2026-03-10 09:00 到现在窗口合格 3820 件，不良 0 件", text, StringComparison.Ordinal);
        Assert.Contains("完成率 76.4%，还差 1180 件", text, StringComparison.Ordinal);

        // 延期预测行（全文）：1180 ÷ 320 = 3.6875h → 20:41:15；区间 best=max(477.5, 400)=477.5 → 19:28；延期 41.25 → 41 分钟
        Assert.Contains(
            "延期预测 WO-20260310-003：存在延期风险。订单 5000 件，已完成 3820 件，剩余 1180 件；" +
            "当前有效产能 320 件/小时（最近 30 分钟速度，可信度高），预计完成 20:41，区间 19:28~20:41，" +
            "计划完成 20:00，预计延期 41 分钟。主要影响因素：停机比例高。",
            text, StringComparison.Ordinal);

        // 口径行
        Assert.Contains("延期预测口径：速度取最近 30 分钟实际观测（停机算在窗口内）", text, StringComparison.Ordinal);

        // 今天已完成工单行
        Assert.Contains("今天已完成工单 WO-20260310-002，注塑机A2，产品 拖布组件，合格 1000 件，不良 0 件。", text, StringComparison.Ordinal);

        // 历史回放行：checkpoint 09:00 预计 11:00，实际 10:00 → 误差 +60 分钟，±30 内 0 单
        Assert.Contains(
            "历史回放：今天按运行时长 75% 重跑了 1 个已完成工单，平均绝对误差 60.0 分钟，±30 分钟内 0 单，" +
            "最大绝对误差 60.0 分钟。这是预测当时的误差，用来评估预测的可信度。",
            text, StringComparison.Ordinal);

        // 产品名行（种类非件数）
        Assert.Contains("今天工单上的产品名称：扫地机外壳、拖布组件。这是种类，不是件数。", text, StringComparison.Ordinal);
    }

    /// <summary>无速度源（无日志、无额定产能、无运行时）→ 无法预测，不出预测行与口径行。</summary>
    [Fact]
    public void ReadSection_ListWorkOrders_WithoutSpeedSource_SkipsPrediction()
    {
        var now = new DateTime(2026, 3, 10, 17, 0, 0);
        var day = now.Date;
        var settings = new AppSettings();
        settings.Shifts.Clear();
        var history = new InMemoryHistoryService();
        var d1 = new Device { Id = "d1", Name = "注塑机A1", TargetCycle = 0 };
        var orders = new WorkOrderRepository(null!, null!);
        orders.WorkOrders.Add(new WorkOrder
        {
            OrderNo = "WO-20260310-004",
            ProductName = "基站组件",
            DeviceId = "d1",
            DeviceName = "注塑机A1",
            TargetQuantity = 100,
            Status = WorkOrderStatus.Running,
            StartedAt = day.AddHours(16),
        });

        var sheet = CreateOrderSheet(history, orders, settings, (d1, null));
        var text = sheet.ReadSection("list_work_orders", now, null, null, null);

        Assert.Contains("进行中工单 WO-20260310-004", text, StringComparison.Ordinal);
        Assert.DoesNotContain("延期预测", text, StringComparison.Ordinal);
    }

    /// <summary>无观测速度 → 回退额定产能 300；无计划完成时间 → 不计算延期；区间收敛不出区间文本。</summary>
    [Fact]
    public void ReadSection_ListWorkOrders_FallsBackToRatedCycle_WhenNoObservation()
    {
        var now = new DateTime(2026, 3, 10, 17, 0, 0);
        var day = now.Date;
        var settings = new AppSettings();
        settings.Shifts.Clear();
        var history = new InMemoryHistoryService();
        var d1 = new Device { Id = "d1", Name = "注塑机A1", TargetCycle = 300 };
        var d1Runtime = new DeviceRuntime(d1) { StatusWord = (int)DeviceStatus.Running };
        var orders = new WorkOrderRepository(null!, null!);
        orders.WorkOrders.Add(new WorkOrder
        {
            OrderNo = "WO-20260310-005",
            ProductName = "齿轮圈",
            DeviceId = "d1",
            DeviceName = "注塑机A1",
            TargetQuantity = 300,
            Status = WorkOrderStatus.Running,
            StartedAt = day.AddHours(16),
        });

        var sheet = CreateOrderSheet(history, orders, settings, (d1, d1Runtime));
        var text = sheet.ReadSection("list_work_orders", now, null, null, null);

        // 300 ÷ 300 = 1 小时 → 17:00 + 1h = 18:00；额定产能只作乐观上界且无观测 → 区间收敛
        Assert.Contains(
            "延期预测 WO-20260310-005：目前无延期风险。订单 300 件，已完成 0 件，剩余 300 件；" +
            "当前有效产能 300 件/小时（额定产能，可信度低），预计完成 18:00，计划完成时间未设置，不计算延期。",
            text, StringComparison.Ordinal);
    }

    /// <summary>空工单仓储 → 各空态文案，不出预测行。</summary>
    [Fact]
    public void ReadSection_ListWorkOrders_EmptyRepository_SaysNoOrders()
    {
        var now = new DateTime(2026, 3, 10, 17, 0, 0);
        var settings = new AppSettings();
        settings.Shifts.Clear();
        var history = new InMemoryHistoryService();
        var d1 = new Device { Id = "d1", Name = "注塑机A1", TargetCycle = 400 };
        var orders = new WorkOrderRepository(null!, null!);

        var sheet = CreateOrderSheet(history, orders, settings, (d1, null));
        var text = sheet.ReadSection("list_work_orders", now, null, null, null);

        Assert.Contains("没有进行中的工单。", text, StringComparison.Ordinal);
        Assert.Contains("今天没有已结束的工单。", text, StringComparison.Ordinal);
        Assert.Contains("今天没有可回放的工单。", text, StringComparison.Ordinal);
        Assert.Contains("今天工单上没有产品名称。", text, StringComparison.Ordinal);
        Assert.DoesNotContain("延期预测", text, StringComparison.Ordinal);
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

    /// <summary>工单段测试专用：注入真实 WorkOrderRepository（无 DB 构造）+ 设备与可选运行时。</summary>
    private static AssistantFactSheet CreateOrderSheet(
        InMemoryHistoryService history,
        WorkOrderRepository orders,
        AppSettings settings,
        params (Device Device, DeviceRuntime? Runtime)[] specs)
    {
        var devices = new DeviceRepository(settings);
        foreach (var (device, runtime) in specs)
        {
            devices.Devices.Add(device);
            if (runtime != null)
                devices.Runtimes.Add(runtime);
        }
        return new AssistantFactSheet(
            history,
            history,
            new InMemoryActiveAlarmStateService(),
            history,
            null!,
            devices,
            orders,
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
