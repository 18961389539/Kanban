using System.IO;
using System.Net.Http;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class AssistantReviewFixesTests
{
    // ── 第 9 项：明确但无效的时间条件必须返回错误，绝不回退今天 ──

    [Fact]
    public void InvalidExplicitTimeRange_NeverFallsBackToToday()
    {
        var sheet = CreateSheet(new InMemoryHistoryService());
        var now = new DateTime(2026, 12, 23, 10, 0, 0);

        var future = sheet.ReadSection("list_alarms", now, null, "2099-01-01", null);
        Assert.Contains("这个时间还没到", future, StringComparison.Ordinal);
        Assert.Contains("不会回退到今天的数据", future, StringComparison.Ordinal);

        var tooOld = sheet.ReadSection("list_alarms", now, null, "2020-01-01", null);
        Assert.Contains("超出保留", tooOld, StringComparison.Ordinal);
        Assert.Contains("不会回退到今天的数据", tooOld, StringComparison.Ordinal);

        var unparsable = sheet.ReadSection("list_alarms", now, null, "2025-02-30", null);
        Assert.Contains("无法识别时间条件", unparsable, StringComparison.Ordinal);
        Assert.Contains("不会回退到今天的数据", unparsable, StringComparison.Ordinal);

        // 未指定时间时仍按今天处理，不报错。
        var today = sheet.ReadSection("list_alarms", now, null, null, null);
        Assert.DoesNotContain("不会回退到今天的数据", today, StringComparison.Ordinal);
    }

    // ── 第 10 项：跨窗口活动报警按窗口起点计入 ──

    [Fact]
    public void CrossWindowActiveAlarm_CountsFromWindowStart()
    {
        var now = new DateTime(2026, 12, 23, 10, 0, 0);
        var history = new InMemoryHistoryService();
        // 昨天 22:00 触发、今天 02:00 恢复：今天窗口内应计 2.0 小时，而不是漏掉。
        history.AlarmEvents.Add(Alarm("d1", "a1", "温度过高", AlarmEventType.Triggered, now.Date.AddHours(-2)));
        history.AlarmEvents.Add(Alarm("d1", "a1", "温度过高", AlarmEventType.Recovered, now.Date.AddHours(2)));
        var sheet = CreateSheet(history);

        var text = sheet.ReadSection("query_downtime", now, null, "今天", null);

        Assert.Contains("温度过高，累计 2.0 小时", text, StringComparison.Ordinal);
    }

    // ── 第 1 / 4 项：指标、设备、时间、单位校验；用户问题不作证据 ──

    [Fact]
    public void FactCheck_UsesOnlyToolEvidence_AndVerifiesAllDimensions()
    {
        string[] evidence = ["2026-12-22 注塑机A1 合格 120 件，综合 OEE 85.0%。"];
        Assert.True(AssistantAnswerCheck.CheckFacts("注塑机A1 合格 120 件，综合 OEE 85.0%。", evidence).IsValid);

        var wrongMetric = AssistantAnswerCheck.CheckFacts("注塑机A1 良品率 120 件。", evidence);
        Assert.False(wrongMetric.IsValid);
        Assert.Contains(wrongMetric.Violations, v => v.Contains("良品率", StringComparison.Ordinal));

        var wrongUnit = AssistantAnswerCheck.CheckFacts("注塑机A1 合格 120 %。", evidence);
        Assert.False(wrongUnit.IsValid);
        Assert.Contains(wrongUnit.Violations, v => v.Contains("单位", StringComparison.Ordinal));

        var wrongDevice = AssistantAnswerCheck.CheckFacts(
            "注塑机B2 合格 120 件。", evidence, "注塑机B2 的产量", "设备：注塑机B2");
        Assert.False(wrongDevice.IsValid);
        Assert.Contains(wrongDevice.Violations, v => v.Contains("注塑机B2", StringComparison.Ordinal));

        var wrongTime = AssistantAnswerCheck.CheckFacts(
            "2026-12-21 注塑机A1 合格 120 件。", evidence);
        Assert.False(wrongTime.IsValid);
        Assert.Contains(wrongTime.Violations, v => v.Contains("时间范围", StringComparison.Ordinal));

        // 用户问题里出现 999 不能当成数据库证据。
        var userNumber = AssistantAnswerCheck.CheckFacts("注塑机A1 合格 999 件。", evidence, "注塑机A1 合格 999 件吗？");
        Assert.False(userNumber.IsValid);
        Assert.Contains(userNumber.Violations, v => v.Contains("数值不在原始证据里", StringComparison.Ordinal));
    }

    // ── 第 2 项：按复杂度分配工具预算 ──

    [Fact]
    public void ToolBudget_ScalesWithTaskComplexity()
    {
        var simple = AssistantToolBudget.For("今天有哪些报警");
        var complex = AssistantToolBudget.For("对比去年和本月每台设备的 OEE 趋势并分析根因，联网查一下标准规范");
        Assert.True(simple < complex, $"简单 {simple} 应小于复杂 {complex}");
        Assert.True(simple >= AssistantToolBudget.MinRounds);
        Assert.True(complex <= AssistantConversation.MaxToolRounds);
        Assert.True(AssistantToolBudget.For("今天有哪些报警", ["a", "b", "c", "d"]) > simple);
    }

    // ── 第 5 项：工具权限显式声明，未知工具默认管理员 ──

    [Fact]
    public void ToolCatalog_DeclaresEveryRoleExplicitly_AndFailsClosed()
    {
        Assert.Equal(AssistantToolCatalog.All.Count, AssistantToolCatalog.All.Select(tool => tool.Name).Distinct().Count());
        Assert.Null(AssistantToolCatalog.RequiredRole("query_output"));
        Assert.Equal(UserRole.Admin, AssistantToolCatalog.RequiredRole("list_accounts"));
        Assert.Equal(UserRole.Engineer, AssistantToolCatalog.RequiredRole("list_recipes"));
        Assert.Equal(UserRole.Admin, AssistantToolCatalog.RequiredRole("future_undeclared_tool"));
        Assert.Equal(AssistantToolCatalog.All.First(t => t.Name == "query_output").RequiredRole,
            AssistantToolCatalog.RequiredRole("query_output"));
    }

    // ── 第 6 项：截断带结构化摘要与分页，总长度受控 ──

    [Fact]
    public void ToolLimit_IncludesStructuredSummaryAndPagingWithinBudget()
    {
        var lines = Enumerable.Range(0, 200).Select(i => $"报警记录 设备{i} 温度过高 {i:yyyy} 触发。").ToList();
        var text = string.Join("\n", lines);
        var result = AssistantToolBroker.Limit(text, toolName: "list_alarms");

        Assert.Contains("只带了前面一段", result, StringComparison.Ordinal);
        Assert.Contains("[摘要]", result, StringComparison.Ordinal);
        Assert.Contains("报警记录", result, StringComparison.Ordinal);
        Assert.Contains("[分页]", result, StringComparison.Ordinal);
        Assert.True(result.Length <= AssistantToolBroker.MaxResultChars);
        Assert.True(result.Length < text.Length);
    }

    // ── 第 7 项：异常按超时 / 网络 / 权限 / 失败分类 ──

    [Fact]
    public void ToolFailure_IsClassified()
    {
        Assert.Contains("超时", AssistantToolBroker.DescribeFailure("web_fetch", new TimeoutException(), CancellationToken.None), StringComparison.Ordinal);
        Assert.Contains("网络", AssistantToolBroker.DescribeFailure("web_search", new HttpRequestException("down"), CancellationToken.None), StringComparison.Ordinal);
        Assert.Contains("权限", AssistantToolBroker.DescribeFailure("read_log", new UnauthorizedAccessException(), CancellationToken.None), StringComparison.Ordinal);
        Assert.Contains("查询失败", AssistantToolBroker.DescribeFailure("list_alarms", new InvalidDataException("bad"), CancellationToken.None), StringComparison.Ordinal);
    }

    // ── 第 8 项：联网工具异步等待，不阻塞 ──

    [Fact]
    public async Task ToolBroker_ExecutesWebToolsAsynchronously()
    {
        var web = new AsyncWebTools();
        var broker = new AssistantToolBroker(null!, null!, new AdminAuth(), web: web);
        var result = await broker.ExecuteAsync("web_search", "{\"query\":\"test\"}", DateTime.Now, null, "查资料", CancellationToken.None);

        Assert.Equal("web-ok", result);
        Assert.True(web.CompletedAsynchronously);
    }

    // ── 第 11 / 12 项：上下文按模型配置，思考强度按任务动态选择 ──

    [Fact]
    public void ModelConfig_InfersContext_AndSelectsEffortByTask()
    {
        var config = new AiModelConfig { ModelName = "qwen4-35b-a3b-256k" };
        Assert.Equal(256 * 1024, config.EffectiveContextTokens);
        config.ModelName = "unknown-model";
        Assert.Equal(AiModelConfig.DefaultContextTokens, config.EffectiveContextTokens);
        config.ContextTokens = 65536;
        Assert.Equal(65536, config.EffectiveContextTokens);
        Assert.Equal(65536, config.CreateSnapshot().ContextTokens);

        Assert.Equal("low", AiModelConfig.SelectEffort("max", "今天有哪些报警"));
        Assert.Equal("medium", AiModelConfig.SelectEffort("max", "对比昨天和今天的 OEE 趋势"));
        Assert.Equal("high", AiModelConfig.SelectEffort("max", "分析停机根因并提出改进方案"));
        Assert.Equal("none", AiModelConfig.SelectEffort("none", "分析停机根因"));
    }

    // ── 第 13 项：读写数据库名单分离 ──

    [Fact]
    public void SqlExecutor_SeparatesReadAndWriteDatabases()
    {
        Assert.Contains("production_logs", AssistantSqlExecutor.ReadDatabases.Keys);
        Assert.DoesNotContain("production_logs", AssistantSqlExecutor.WritableDatabases);
        Assert.Contains("work_orders", AssistantSqlExecutor.WritableDatabases);
        Assert.Equal(AssistantSqlExecutor.ReadDatabases.Keys, AssistantSqlExecutor.Databases.Keys);
    }

    // ── 第 14 项：问答审计摘要 ──

    [Fact]
    public void AskAudit_CarriesRequestTimingModelAndToolStatus()
    {
        var audit = new AssistantAskAudit(
            "req-1", "qwen-test", 3, 24, 4, ["ok", "ok", "empty", "timeout"], 1, "数值不在原始证据里", 1234);
        Assert.Equal("req-1", audit.RequestId);
        Assert.Equal("qwen-test", audit.Model);
        Assert.Equal(1234, audit.ElapsedMs);
        Assert.Equal("empty:1,ok:2,timeout:1", audit.ToolResultSummary);
    }

    private static AssistantFactSheet CreateSheet(InMemoryHistoryService history)
    {
        var settings = new AppSettings();
        var devices = new DeviceRepository(settings);
        devices.Devices.Add(new Device { Id = "d1", Name = "注塑机A1", TargetCycle = 100 });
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

    private static AlarmEventRecord Alarm(string deviceId, string alarmId, string name, AlarmEventType type, DateTime time)
        => new()
        {
            DeviceId = deviceId,
            DeviceName = "注塑机A1",
            AlarmId = alarmId,
            AlarmName = name,
            EventType = type,
            EventTime = time,
        };

    private sealed class AdminAuth : IAuthorizationService
    {
        public bool IsInRole(UserRole required) => true;
        public bool CanManageDevices => true;
        public bool CanManageSystem => true;
        public event EventHandler? AuthorizationChanged
        {
            add { }
            remove { }
        }
    }

    private sealed class AsyncWebTools : IAssistantWebTools
    {
        public bool CompletedAsynchronously { get; private set; }

        public Task<string> SearchAsync(string query, CancellationToken cancellationToken)
            => Complete();

        public Task<string> FetchAsync(string url, CancellationToken cancellationToken)
            => Complete();

        private async Task<string> Complete()
        {
            await Task.Yield();
            CompletedAsynchronously = true;
            return "web-ok";
        }
    }
}
