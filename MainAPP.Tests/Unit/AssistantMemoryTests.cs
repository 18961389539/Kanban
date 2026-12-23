using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class AssistantMemoryTests : IDisposable
{
    private readonly string _directory;
    private readonly string _path;
    private static readonly DateTime Day1 = new(2026, 12, 22, 9, 0, 0);
    private static readonly DateTime Day2 = new(2026, 12, 23, 10, 0, 0);

    public AssistantMemoryTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "kanban-memory-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _path = Path.Combine(_directory, "assistant_memory.json");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private AssistantMemoryService NewService(Func<int>? days = null)
        => new(new AssistantMemoryStore(_path, days ?? (() => 7)));

    // ──────────── 四层记忆：短期默认 7 天可配置，用户/设备长期 ────────────

    [Fact]
    public void ShortTermMemory_ExpiresAfterSevenDays_AndDaysAreConfigurable()
    {
        var service = NewService();
        var user = service.ExecuteTool(
            AssistantActionPolicy.ToolSaveMemory,
            """{"kind":"user","content":"偏好柱状图","metric":"OEE","chart_type":"bar"}""",
            Day1,
            null);
        var device = service.ExecuteTool(
            AssistantActionPolicy.ToolSaveMemory,
            """{"kind":"device","device":"3号设备","content":"换型后夹具易松动"}""",
            Day1,
            null);
        var watch = service.ExecuteTool(
            AssistantActionPolicy.ToolFollowTopic,
            """{"device":"3号设备","topic":"夹具报警"}""",
            Day1,
            null);

        var entries = service.Store.Active(Day1);
        var userEntry = Assert.Single(entries, entry => entry.Kind == AssistantMemoryKind.User);
        var deviceEntry = Assert.Single(entries, entry => entry.Kind == AssistantMemoryKind.Device);
        var watchEntry = Assert.Single(entries, entry => entry.IsWatch);

        // 用户记忆、设备记忆长期保留；短期关注任务 7 天后过期。
        Assert.Null(userEntry.ExpiresAt);
        Assert.Null(deviceEntry.ExpiresAt);
        Assert.Equal(Day1.AddDays(7), watchEntry.ExpiresAt);
        Assert.Contains("M0001", user, StringComparison.Ordinal);
        Assert.Contains("M0003", watch, StringComparison.Ordinal);

        // 过期后短期记忆不再返回，长期记忆仍然有效。
        var afterWeek = Day1.AddDays(8);
        var active = service.Store.Active(afterWeek);
        Assert.DoesNotContain(active, entry => entry.IsWatch);
        Assert.Contains(active, entry => entry.Kind == AssistantMemoryKind.User);
        Assert.Contains(active, entry => entry.Kind == AssistantMemoryKind.Device);

        // 过期条目在落盘清理时被移除；长期记忆保留。
        service.Store.Prune(afterWeek);
        Assert.DoesNotContain(service.Store.Snapshot(), entry => entry.IsWatch);
        Assert.Equal(2, service.Store.Snapshot().Count);

        // 保留天数可配置。
        var shortService = NewService(() => 3);
        shortService.ExecuteTool(
            AssistantActionPolicy.ToolFollowTopic,
            """{"device":"2号设备","topic":"停机"}""",
            Day1,
            null);
        var shortWatch = Assert.Single(shortService.Store.Active(Day1), entry => entry.IsWatch);
        Assert.Equal(Day1.AddDays(3), shortWatch.ExpiresAt);
        Assert.Equal(3, shortService.Store.ShortTermDays);
    }

    [Fact]
    public void Memories_PersistAcrossSessions_AndCorruptFileFallsBackToEmpty()
    {
        var service = NewService();
        service.ExecuteTool(
            AssistantActionPolicy.ToolSaveMemory,
            """{"kind":"device","device":"3号设备","content":"主轴轴承已更换"}""",
            Day1,
            null);

        // 重新创建服务，模拟下一次程序启动。
        var reopened = NewService();
        var entry = Assert.Single(reopened.Store.Active(Day1));
        Assert.Equal("3号设备", entry.Device);
        Assert.Equal("主轴轴承已更换", entry.Content);

        File.WriteAllText(_path, "{ not json");
        Assert.Empty(reopened.Store.Active(Day1));
    }

    [Fact]
    public void Save_DedupesSameWatchTask_AndRefreshesExpiry()
    {
        var service = NewService();
        service.ExecuteTool(
            AssistantActionPolicy.ToolFollowTopic,
            """{"device":"3号设备","topic":"夹具报警"}""",
            Day1,
            null);
        service.ExecuteTool(
            AssistantActionPolicy.ToolFollowTopic,
            """{"device":"3号设备","topic":"夹具报警"}""",
            Day2,
            null);

        var watch = Assert.Single(service.Store.Active(Day2), entry => entry.IsWatch);
        Assert.Equal("M0001", watch.Id);
        Assert.Equal(Day2.AddDays(7), watch.ExpiresAt);
        Assert.Equal(Day1, watch.CreatedAt);
        Assert.Equal(Day2, watch.UpdatedAt);
        Assert.Equal(2, watch.UseCount);
    }

    // ──────────── 工具调用：save_memory / follow_topic / list_memories / forget_memory ────────────

    [Fact]
    public void SaveMemory_ResolvesSelectedDevice_AndValidatesArguments()
    {
        var service = NewService();
        var saved = service.ExecuteTool(
            AssistantActionPolicy.ToolSaveMemory,
            """{"kind":"device","device":"这台","content":"换型后夹具易松动"}""",
            Day1,
            "3号设备");
        Assert.Contains("已保存", saved, StringComparison.Ordinal);

        var entry = Assert.Single(service.Store.Active(Day1));
        Assert.Equal(AssistantMemoryKind.Device, entry.Kind);
        Assert.Equal("3号设备", entry.Device);
        Assert.Null(entry.ExpiresAt);

        Assert.Equal(
            AssistantMemoryVocabulary.ContentRequired,
            service.ExecuteTool(AssistantActionPolicy.ToolSaveMemory, """{"kind":"user"}""", Day1, null));
        Assert.Equal(
            AssistantMemoryVocabulary.KindInvalid,
            service.ExecuteTool(AssistantActionPolicy.ToolSaveMemory, """{"kind":"bogus","content":"x"}""", Day1, null));
    }

    [Fact]
    public void FollowTopic_InfersQueryToolAndArguments_AndHonorsExplicitTool()
    {
        var service = NewService();
        service.ExecuteTool(
            AssistantActionPolicy.ToolFollowTopic,
            """{"device":"这台","topic":"夹具报警"}""",
            Day1,
            "3号设备");

        var alarm = Assert.Single(service.Store.Active(Day1), entry => entry.IsWatch);
        Assert.Equal("list_alarms", alarm.QueryTool);
        using (var doc = JsonDocument.Parse(alarm.QueryArgumentsJson))
        {
            Assert.Equal("3号设备", doc.RootElement.GetProperty("device").GetString());
            Assert.Equal(AssistantMemoryVocabulary.WatchDefaultPeriod, doc.RootElement.GetProperty("period").GetString());
        }

        service.ExecuteTool(
            AssistantActionPolicy.ToolFollowTopic,
            """{"device":"2号设备","topic":"OEE 下降"}""",
            Day1,
            null);
        var oee = Assert.Single(service.Store.Active(Day1), entry => entry.Topic == "OEE 下降");
        Assert.Equal("query_oee", oee.QueryTool);

        // 显式 query_tool 优先；不在白名单内的工具（如 query_sql）会被忽略并按主题推断。
        service.ExecuteTool(
            AssistantActionPolicy.ToolFollowTopic,
            """{"device":"4号设备","topic":"设备异响","query_tool":"query_downtime","query_arguments":"{\"period\":\"近30天\",\"device\":\"4号设备\"}"}""",
            Day1,
            null);
        var explicitTool = Assert.Single(service.Store.Active(Day1), entry => entry.Device == "4号设备");
        Assert.Equal("query_downtime", explicitTool.QueryTool);
        Assert.Contains("近30天", explicitTool.QueryArgumentsJson, StringComparison.Ordinal);

        service.ExecuteTool(
            AssistantActionPolicy.ToolFollowTopic,
            """{"device":"5号设备","topic":"报警","query_tool":"query_sql"}""",
            Day1,
            null);
        var rejected = Assert.Single(service.Store.Active(Day1), entry => entry.Device == "5号设备");
        Assert.Equal("list_alarms", rejected.QueryTool);

        Assert.Equal(
            AssistantMemoryVocabulary.WatchDeviceRequired,
            service.ExecuteTool(AssistantActionPolicy.ToolFollowTopic, """{"topic":"夹具报警"}""", Day1, null));
        Assert.Equal(
            AssistantMemoryVocabulary.WatchTopicRequired,
            service.ExecuteTool(AssistantActionPolicy.ToolFollowTopic, """{"device":"3号设备"}""", Day1, null));
    }

    [Fact]
    public void ListMemories_AndForgetMemory_Work()
    {
        var service = NewService();
        service.ExecuteTool(
            AssistantActionPolicy.ToolSaveMemory,
            """{"kind":"user","content":"关注 OEE","metric":"OEE"}""",
            Day1,
            null);
        service.ExecuteTool(
            AssistantActionPolicy.ToolFollowTopic,
            """{"device":"3号设备","topic":"夹具报警"}""",
            Day1,
            null);

        var listed = service.ExecuteTool(AssistantActionPolicy.ToolListMemories, "{}", Day1, null);
        Assert.Contains("M0001", listed, StringComparison.Ordinal);
        Assert.Contains("M0002", listed, StringComparison.Ordinal);
        Assert.Contains(AssistantMemoryVocabulary.LabelWatch, listed, StringComparison.Ordinal);

        Assert.Equal("已删除记忆 M0001。", service.ExecuteTool(AssistantActionPolicy.ToolForgetMemory, """{"id":"M0001"}""", Day1, null));
        Assert.Equal("没有找到编号为 M0001 的记忆。", service.ExecuteTool(AssistantActionPolicy.ToolForgetMemory, """{"id":"M0001"}""", Day1, null));
        Assert.Equal(AssistantMemoryVocabulary.ForgetIdRequired, service.ExecuteTool(AssistantActionPolicy.ToolForgetMemory, "{}", Day1, null));
        Assert.Single(service.Store.Active(Day1));
    }

    [Fact]
    public void ToolCatalog_ExposesMemoryTools_AndPolicyTreatsThemAsL1()
    {
        foreach (var role in new[] { Kanban.Collector.Core.Models.UserRole.Operator, Kanban.Collector.Core.Models.UserRole.Engineer, Kanban.Collector.Core.Models.UserRole.Admin })
        {
            var names = AssistantToolCatalog.ForRole(role).Select(tool => tool.Name).ToList();
            Assert.Contains(AssistantActionPolicy.ToolSaveMemory, names);
            Assert.Contains(AssistantActionPolicy.ToolFollowTopic, names);
            Assert.Contains(AssistantActionPolicy.ToolListMemories, names);
            Assert.Contains(AssistantActionPolicy.ToolForgetMemory, names);
            Assert.True(AssistantToolCatalog.IsAllowed(AssistantActionPolicy.ToolSaveMemory, role));
        }

        foreach (var name in new[]
                 {
                     AssistantActionPolicy.ToolSaveMemory,
                     AssistantActionPolicy.ToolFollowTopic,
                     AssistantActionPolicy.ToolListMemories,
                     AssistantActionPolicy.ToolForgetMemory,
                 })
        {
            Assert.Equal(AssistantActionLevel.L1, AssistantActionPolicy.Classify(name));
            Assert.True(AssistantActionPolicy.IsToolAvailable(name));
            Assert.False(AssistantActionPolicy.IsBusinessTool(name));
        }
    }

    // ──────────── 提示词注入：短期 / 用户 / 设备各自带上时间与规则 ────────────

    [Fact]
    public void BuildContext_InjectsThreePersistentLayers_WithFreshnessRulesAndSkipsExpired()
    {
        var service = NewService();
        service.ExecuteTool(
            AssistantActionPolicy.ToolSaveMemory,
            """{"kind":"user","content":"偏好柱状图","metric":"OEE","chart_type":"bar"}""",
            Day1,
            null);
        service.ExecuteTool(
            AssistantActionPolicy.ToolSaveMemory,
            """{"kind":"device","device":"3号设备","content":"换型后夹具易松动"}""",
            Day1,
            null);
        service.ExecuteTool(
            AssistantActionPolicy.ToolFollowTopic,
            """{"device":"3号设备","topic":"夹具报警"}""",
            Day1,
            null);
        service.Store.Save(new AssistantMemoryDraft(
            AssistantMemoryKind.ShortTerm,
            "已过期的旧分析任务",
            Device: "3号设备",
            Topic: AssistantMemoryVocabulary.TopicAnalysisTask), Day1.AddDays(-20));

        var context = service.BuildContext(Day2, "3号设备", "现在情况怎么样");

        Assert.Contains(AssistantMemoryVocabulary.PromptHeader, context, StringComparison.Ordinal);
        Assert.Contains("仅作线索", context, StringComparison.Ordinal);
        Assert.Contains("重新调用工具查询", context, StringComparison.Ordinal);
        Assert.Contains(AssistantMemoryVocabulary.PromptUserHeader, context, StringComparison.Ordinal);
        Assert.Contains("常用指标：OEE", context, StringComparison.Ordinal);
        Assert.Contains("偏好图表：柱状图", context, StringComparison.Ordinal);
        Assert.Contains(AssistantMemoryVocabulary.PromptDeviceHeader, context, StringComparison.Ordinal);
        Assert.Contains("换型后夹具易松动", context, StringComparison.Ordinal);
        Assert.Contains(AssistantMemoryVocabulary.PromptWatchHeader, context, StringComparison.Ordinal);
        Assert.Contains("夹具报警", context, StringComparison.Ordinal);
        Assert.Contains("2026-12-29 09:00", context, StringComparison.Ordinal);
        Assert.DoesNotContain("已过期的旧分析任务", context, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildContext_IsEmpty_WhenNothingIsRemembered()
    {
        var service = NewService();
        Assert.Equal("", service.BuildContext(Day1, null, "今天产量"));
    }

    // ──────────── 追问触发关注任务重查：带查询时间与有效期 ────────────

    [Fact]
    public async Task FollowUpQuestion_ReRunsWatchTask_AndInjectsFreshResultWithQueryTimeAndValidity()
    {
        var service = NewService();
        service.ExecuteTool(
            AssistantActionPolicy.ToolFollowTopic,
            """{"device":"3号设备","topic":"夹具报警"}""",
            Day1,
            null);

        var broker = new RecordingBroker("当前未恢复报警 1 条：3号设备 夹具报警。");
        var chat = new ScriptedChat("3号设备 夹具报警当前仍未恢复。");
        var conversation = new AssistantConversation(chat, broker, service, () => Day2);

        await conversation.AskAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/"), "sk-test", "test-model"),
            "昨天那个问题怎么样了？",
            "来源页：AI问答",
            "3号设备",
            _ => { },
            new List<string>(),
            CancellationToken.None);

        // 按保存的关注任务重新调用了查询工具，参数仍指向 3 号设备和夹具报警。
        var call = Assert.Single(broker.Calls);
        Assert.Equal("list_alarms", call.Name);
        Assert.Contains("3号设备", call.Arguments, StringComparison.Ordinal);

        // 提示里带上了关注任务、最新查询时间、有效期和重新取到的数据。
        Assert.Contains("关注任务最新查询", chat.User, StringComparison.Ordinal);
        Assert.Contains("查询时间 2026-12-23 10:00:00", chat.User, StringComparison.Ordinal);
        Assert.Contains("有效期至 2026-12-23 10:05:00", chat.User, StringComparison.Ordinal);
        Assert.Contains("当前未恢复报警 1 条：3号设备 夹具报警。", chat.User, StringComparison.Ordinal);
        Assert.Contains("以此为准", chat.User, StringComparison.Ordinal);
        Assert.Contains("旧结论", chat.User, StringComparison.Ordinal);
        Assert.Contains("问题：昨天那个问题怎么样了？", chat.User, StringComparison.Ordinal);

        // 重查后刷新了任务的最近重查时间与数据有效期。
        var watch = Assert.Single(service.Store.Active(Day2), entry => entry.IsWatch);
        Assert.Equal(Day2, watch.LastUsedAt);
        Assert.Equal(Day2, watch.ObservedAt);
        Assert.Equal(Day2.AddMinutes(5), watch.ValidUntil);
    }

    [Fact]
    public async Task UnrelatedQuestion_DoesNotAutoReRunWatchTask_ButStillSeesItAsClue()
    {
        var service = NewService();
        service.ExecuteTool(
            AssistantActionPolicy.ToolFollowTopic,
            """{"device":"3号设备","topic":"夹具报警"}""",
            Day1,
            null);

        var broker = new RecordingBroker("今天合格 10 件。");
        var chat = new ScriptedChat("今天产量正常。");
        var conversation = new AssistantConversation(chat, broker, service, () => Day2);

        await conversation.AskAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/"), "sk-test", "test-model"),
            "今天的产量",
            null,
            null,
            _ => { },
            new List<string>(),
            CancellationToken.None);

        Assert.Empty(broker.Calls);
        Assert.Contains(AssistantMemoryVocabulary.PromptWatchHeader, chat.User, StringComparison.Ordinal);
        Assert.DoesNotContain("关注任务最新查询", chat.User, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MentioningWatchedDeviceOrTopic_TriggersRequery()
    {
        var service = NewService();
        service.ExecuteTool(
            AssistantActionPolicy.ToolFollowTopic,
            """{"device":"3号设备","topic":"夹具报警"}""",
            Day1,
            null);

        var broker = new RecordingBroker("报警 2 条。");
        var chat = new ScriptedChat("夹具报警共 2 条。");
        var conversation = new AssistantConversation(chat, broker, service, () => Day2);

        await conversation.AskAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/"), "sk-test", "test-model"),
            "3号设备的夹具报警现在还有吗？",
            null,
            null,
            _ => { },
            new List<string>(),
            CancellationToken.None);

        Assert.Single(broker.Calls);
        Assert.Contains("关注任务最新查询", chat.User, StringComparison.Ordinal);
    }

    // ──────────── 工具结果时效：历史数据带查询时间/有效期，实时状态必须重查 ────────────

    [Fact]
    public async Task ToolResults_CarryQueryTimeAndValidity_RealtimeRequiresRequery()
    {
        var chat = new ToolCallingChat("list_runtime", "运行 12 件。");
        var conversation = new AssistantConversation(chat, new RecordingBroker("运行 12 件。"), memory: null, () => Day2);

        await conversation.AskAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/"), "sk-test", "test-model"),
            "现在怎么样",
            null,
            "3号设备",
            _ => { },
            new List<string>(),
            CancellationToken.None);

        var toolResult = Assert.Single(chat.ToolResults);
        Assert.Contains("查询时间 2026-12-23 10:00:00", toolResult, StringComparison.Ordinal);
        Assert.Contains("实时状态", toolResult, StringComparison.Ordinal);
        Assert.Contains("仅查询时刻有效", toolResult, StringComparison.Ordinal);
        Assert.Contains("再次引用必须重新查询", toolResult, StringComparison.Ordinal);
        Assert.Contains("有效期至 2026-12-23 10:05:00", toolResult, StringComparison.Ordinal);
        Assert.Contains("运行 12 件。", toolResult, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HistoricalToolResults_CarryQueryTimeAndDayValidity()
    {
        var chat = new ToolCallingChat("query_output", "今天合格 10 件。");
        var conversation = new AssistantConversation(chat, new RecordingBroker("今天合格 10 件。"), memory: null, () => Day2);

        await conversation.AskAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/"), "sk-test", "test-model"),
            "今天的产量",
            null,
            null,
            _ => { },
            new List<string>(),
            CancellationToken.None);

        var toolResult = Assert.Single(chat.ToolResults);
        Assert.Contains("查询时间 2026-12-23 10:00:00", toolResult, StringComparison.Ordinal);
        Assert.Contains("历史数据", toolResult, StringComparison.Ordinal);
        Assert.Contains("有效期至 2026-12-24 10:00:00", toolResult, StringComparison.Ordinal);
        Assert.Contains("今天合格 10 件。", toolResult, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatToolResult_LeavesNonDataToolsUntouched()
    {
        Assert.Equal("ok", AssistantMemoryService.FormatToolResult("render_chart", "ok", Day2));
        Assert.Equal("已保存", AssistantMemoryService.FormatToolResult(AssistantActionPolicy.ToolSaveMemory, "已保存", Day2));
        Assert.Equal("写入完成", AssistantMemoryService.FormatToolResult(AssistantActionPolicy.ToolSaveAnalysisReport, "写入完成", Day2));

        var mixed = AssistantMemoryService.FormatToolResult("list_alarms", "当前未恢复报警 0 条。", Day2);
        Assert.Contains("同时包含当前实时状态", mixed, StringComparison.Ordinal);
        Assert.Contains("仅查询时刻有效", mixed, StringComparison.Ordinal);
    }

    // ──────────── 自动短期记忆 & 业务写入转设备记忆 ────────────

    [Fact]
    public async Task SuccessfulAsk_RecordsRecentDeviceAndAnalysisTask_AsShortTermMemory()
    {
        var service = NewService();
        var chat = new ToolCallingChat("query_output", "合格 10 件。");
        var conversation = new AssistantConversation(chat, new RecordingBroker("合格 10 件。"), service, () => Day2);

        await conversation.AskAsync(
            new LlmEndpoint(new Uri("http://127.0.0.1:9/"), "sk-test", "test-model"),
            "今天产量",
            null,
            "3号设备",
            _ => { },
            new List<string>(),
            CancellationToken.None);

        var active = service.Store.Active(Day2);
        var recent = Assert.Single(active, entry => entry.Topic == AssistantMemoryVocabulary.TopicRecentDevice);
        Assert.Equal("3号设备", recent.Device);
        Assert.Equal(Day2.AddDays(7), recent.ExpiresAt);
        var task = Assert.Single(active, entry => entry.Topic == AssistantMemoryVocabulary.TopicAnalysisTask);
        Assert.Equal("今天产量", task.Content);
        Assert.Equal("3号设备", task.Device);

        // 短期记忆到期后不再注入。
        Assert.DoesNotContain(service.Store.Active(Day2.AddDays(8)), entry => entry.Kind == AssistantMemoryKind.ShortTerm);
    }

    [Fact]
    public void MaintenanceActionResult_BecomesLongTermDeviceMemory()
    {
        var service = NewService();
        var result = new AssistantActionResult(
            AssistantActionOutcome.Executed,
            "已创建维修工单 MO-20261223-001。",
            "MO-20261223-001");

        service.NoteAction(
            AssistantActionPolicy.ToolCreateMaintenanceOrder,
            """{"device":"3号设备","title":"夹具松动"}""",
            result,
            Day2,
            null);

        var memory = Assert.Single(service.Store.Active(Day2.AddDays(200)));
        Assert.Equal(AssistantMemoryKind.Device, memory.Kind);
        Assert.Equal("3号设备", memory.Device);
        Assert.Contains("MO-20261223-001", memory.Content, StringComparison.Ordinal);
        Assert.Equal(AssistantMemoryVocabulary.ActionLabelMaintenanceOrder, memory.Topic);

        // 未执行/被取消的动作不进入设备记忆。
        service.NoteAction(
            AssistantActionPolicy.ToolCreateMaintenanceOrder,
            """{"device":"4号设备","title":"测试"}""",
            new AssistantActionResult(AssistantActionOutcome.Cancelled, "已取消"),
            Day2,
            null);
        Assert.DoesNotContain(service.Store.Active(Day2), entry => entry.Device == "4号设备");
    }

    [Fact]
    public void AppSettings_ShortTermMemoryDays_DefaultsToSeven_AndClamps()
    {
        var settings = new AppSettings();
        Assert.Equal(7, settings.AssistantShortTermMemoryDays);

        settings.AssistantShortTermMemoryDays = 30;
        Assert.Equal(30, settings.AssistantShortTermMemoryDays);

        settings.AssistantShortTermMemoryDays = 0;
        Assert.Equal(1, settings.AssistantShortTermMemoryDays);

        settings.AssistantShortTermMemoryDays = 999;
        Assert.Equal(365, settings.AssistantShortTermMemoryDays);

        Assert.Equal(7, AssistantMemoryStore.NormalizeDays(0));
        Assert.Equal(7, AssistantMemoryStore.NormalizeDays(-3));
        Assert.Equal(365, AssistantMemoryStore.NormalizeDays(1000));
    }

    // ──────────── 测试替身 ────────────

    private sealed class RecordingBroker : IAssistantToolBroker
    {
        private readonly string _reply;

        public RecordingBroker(string reply) => _reply = reply;

        public List<(string Name, string Arguments)> Calls { get; } = [];

        public IReadOnlyList<AssistantToolSpec> Tools => AssistantToolCatalog.All;

        public string Execute(
            string name,
            string argumentsJson,
            DateTime now,
            string? selectedDeviceName,
            string userQuestion,
            CancellationToken cancellationToken)
        {
            Calls.Add((name, argumentsJson));
            return _reply;
        }
    }

    private sealed class ScriptedChat : ILocalLlamaChatClient
    {
        private readonly string _answer;

        public ScriptedChat(string answer) => _answer = answer;

        public string User { get; private set; } = "";

        public List<string> Users { get; } = [];

        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => Task.FromResult(_answer);

        public async IAsyncEnumerable<string> StreamAsync(
            LlmEndpoint endpoint,
            string system,
            string user,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return _answer;
            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint,
            IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools,
            bool allowTools,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var content = messages.Last(message => message.Role == "user").Content ?? "";
            Users.Add(content);
            if (User.Length == 0)
                User = content;
            yield return new AssistantChatDelta(_answer, null);
            await Task.CompletedTask;
        }
    }

    private sealed class ToolCallingChat : ILocalLlamaChatClient
    {
        private readonly string _tool;
        private int _round;

        public ToolCallingChat(string tool, string toolResult)
        {
            _tool = tool;
            _ = toolResult;
        }

        public List<string> ToolResults { get; } = [];

        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => Task.FromResult("查到了。");

        public async IAsyncEnumerable<string> StreamAsync(
            LlmEndpoint endpoint,
            string system,
            string user,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return "查到了。";
            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint,
            IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools,
            bool allowTools,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var last = messages.LastOrDefault(message => message.Role == "tool");
            if (last?.Content != null)
            {
                ToolResults.Add(last.Content);
                yield return new AssistantChatDelta("查到了。", null);
                yield break;
            }

            if (!allowTools)
            {
                yield return new AssistantChatDelta("查到了。", null);
                yield break;
            }

            yield return new AssistantChatDelta(
                null,
                [new AssistantToolCall("c" + _round++, _tool, """{"period":"今天"}""")]);
            await Task.CompletedTask;
        }
    }
}
