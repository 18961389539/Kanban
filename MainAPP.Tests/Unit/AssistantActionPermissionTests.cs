using System.IO;
using System.Text.Json;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class AssistantActionPermissionTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 22, 10, 0, 0);
    private readonly string _dir;
    private readonly AppSettings _settings;
    private readonly DeviceRepository _devices;
    private readonly AssistantActionStore _store;
    private readonly AssistantActionAuditService _audit;
    private readonly RecordingApprover _approver;
    private readonly AssistantActionApprovalService _approvals;
    private readonly AssistantActionService _service;

    public AssistantActionPermissionTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "kanban-actions-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _settings = new AppSettings { ConfigDirectory = _dir };
        _devices = new DeviceRepository(_settings);
        _devices.Devices.Add(new Device { Id = "dA", Name = "设备A" });
        _devices.Devices.Add(new Device { Id = "dB", Name = "设备B" });
        _store = new AssistantActionStore(_settings);
        _audit = new AssistantActionAuditService();
        _approver = new RecordingApprover();
        _approvals = new AssistantActionApprovalService(_approver, _audit);
        _service = new AssistantActionService(_store, _approvals, _audit, _devices);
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

    // ──────────── 验收 1：AI 默认只读 ────────────

    [Fact]
    public void Default_IsReadOnly_AndClassifiesOperations()
    {
        Assert.Equal(AssistantActionLevel.L0, AssistantActionPolicy.Classify("query_oee"));
        Assert.Equal(AssistantActionLevel.L0, AssistantActionPolicy.Classify("list_alarms"));
        Assert.Equal(AssistantActionLevel.L0, AssistantActionPolicy.Classify("query_sql"));
        Assert.Equal(AssistantActionLevel.L0, AssistantActionPolicy.Classify("render_chart"));
        Assert.Equal(AssistantActionLevel.L1, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolSaveAnalysisReport));
        Assert.Equal(AssistantActionLevel.L2, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolCreateMaintenanceOrder));
        Assert.Equal(AssistantActionLevel.L2, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolAddMaintenanceNote));
        Assert.Equal(AssistantActionLevel.L2, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolCreateQualityInvestigation));
        Assert.Equal(AssistantActionLevel.L2, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolCreateFollowupTask));
        Assert.Equal(AssistantActionLevel.L3, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolExecuteSql));
        Assert.Equal(AssistantActionLevel.L3, AssistantActionPolicy.Classify("drop_everything"));
        Assert.Equal(AssistantActionLevel.L3, AssistantActionPolicy.Classify(""));

        // 通用写入工具不再出现在模型可用的工具清单里。
        Assert.DoesNotContain(AssistantToolCatalog.All, tool => tool.Name == "execute_sql");
        foreach (var role in new[] { UserRole.Operator, UserRole.Engineer, UserRole.Admin })
            Assert.DoesNotContain(AssistantToolCatalog.ForRole(role), tool => tool.Name == "execute_sql");

        // 默认策略下 9 个数据库全部不允许 SQL 写入。
        foreach (var database in AssistantSqlExecutor.Databases.Keys)
            Assert.False(AssistantActionPolicy.Default.DecideSqlWrite(database).Allowed, database);

        // 默认策略下通用写入工具被拒绝。
        var decision = AssistantActionPolicy.DecideTool(AssistantActionPolicy.ToolExecuteSql);
        Assert.False(decision.Allowed);
        Assert.Equal(AssistantActionLevel.L3, decision.Level);
    }

    // ──────────── 验收 2：管理员也不能通过 AI 直接修改审计记录 ────────────

    [Fact]
    public void Admin_CannotModifyAuditLogs_ViaAi()
    {
        // 审计库在任何策略下都不可写：即使显式加入 SQL 白名单也仍然是 L3。
        var policy = new AssistantActionPolicy(["audit_logs"]);
        var decision = policy.DecideSqlWrite("audit_logs");
        Assert.False(decision.Allowed);
        Assert.Equal(AssistantActionLevel.L3, decision.Level);
        Assert.Contains("审计记录", decision.Reason, StringComparison.Ordinal);
        Assert.False(AssistantActionPolicy.Default.DecideSqlWrite("audit_logs").Allowed);

        // 管理员调用 execute_sql 也会被策略拦截，不会触达执行器。
        var broker = new AssistantToolBroker(null!, null!, new RoleAuth(UserRole.Admin), new EchoSql());
        var result = broker.Execute(
            "execute_sql",
            "{\"database\":\"audit_logs\",\"sql\":\"DELETE FROM AuditEntries WHERE Id = 1\"}",
            Now, null, "删掉审计", CancellationToken.None);
        Assert.Contains("禁止 AI 直接执行", result, StringComparison.Ordinal);
    }

    // ──────────── 验收 3：生产历史数据默认禁止修改 ────────────

    [Fact]
    public void ProductionHistory_IsForbidden_ByDefault()
    {
        var forbidden = new[]
        {
            "production_logs", "alarm_events", "status_transitions", "defect_history",
            "audit_logs", "datasource_snapshots", "sn_events", "quality",
        };
        foreach (var database in forbidden)
        {
            Assert.Equal(AssistantActionLevel.L3, AssistantActionPolicy.DatabasePolicies[database].Level);
            // 即使显式加入白名单也不可写。
            Assert.False(new AssistantActionPolicy([database]).DecideSqlWrite(database).Allowed, database);
        }

        // 工单库默认也不可写（默认只读）；显式放行后仍需人工审批。
        var defaultWorkOrders = AssistantActionPolicy.Default.DecideSqlWrite("work_orders");
        Assert.False(defaultWorkOrders.Allowed);
        Assert.Contains("AI 默认只读", defaultWorkOrders.Reason, StringComparison.Ordinal);
        var whitelisted = new AssistantActionPolicy(["work_orders"]).DecideSqlWrite("work_orders");
        Assert.True(whitelisted.Allowed);
        Assert.True(whitelisted.RequiresApproval);
        Assert.Equal(AssistantActionLevel.L2, whitelisted.Level);
    }

    // ──────────── 验收 4：需要审批的操作必须显示修改前后的差异 ────────────

    [Fact]
    public void Approval_ShowsBeforeAndAfterDiff()
    {
        var created = Run(AssistantActionPolicy.ToolCreateMaintenanceOrder, new
        {
            device = "设备A",
            title = "主轴异响",
            description = "高速运行时异响",
            priority = "高",
        });

        Assert.Equal(AssistantActionOutcome.Executed, created.Outcome);
        Assert.True(created.DatabaseChanged);
        Assert.Equal("MO-20261222-001", created.RecordId);

        var preview = Assert.Single(_approver.Previews);
        Assert.Equal(AssistantActionLevel.L2, preview.Level);
        Assert.Equal("创建维修工单", preview.Title);
        Assert.Equal("设备A", preview.Target);
        Assert.Contains(preview.Changes, change => change.Field == "工单号" && change.Before == "无" && change.After == "MO-20261222-001");
        Assert.Contains(preview.Changes, change => change.Field == "设备" && change.Before == "无" && change.After == "设备A");
        Assert.Contains(preview.Changes, change => change.Field == "标题" && change.Before == "无" && change.After == "主轴异响");
        Assert.Contains(preview.Changes, change => change.Field == "优先级" && change.Before == "无" && change.After == "高");
        Assert.Contains(preview.Changes, change => change.Field == "状态" && change.Before == "无" && change.After == "待处理");

        var text = preview.ToText();
        Assert.Contains("修改前 → 修改后", text, StringComparison.Ordinal);
        Assert.Contains("工单号：无 → MO-20261222-001", text, StringComparison.Ordinal);
        Assert.Contains("确认执行吗", text, StringComparison.Ordinal);

        // 追加备注：修改前是已有备注，修改后是追加后的内容。
        var firstNote = Run(AssistantActionPolicy.ToolAddMaintenanceNote, new
        {
            order_id = "MO-20261222-001",
            note = "已更换轴承",
        });
        Assert.Equal(AssistantActionOutcome.Executed, firstNote.Outcome);
        var notePreview = _approver.Previews[^1];
        var noteChange = Assert.Single(notePreview.Changes);
        Assert.Equal("备注", noteChange.Field);
        Assert.Equal("无", noteChange.Before);
        Assert.Equal("已更换轴承", noteChange.After);

        var secondNote = Run(AssistantActionPolicy.ToolAddMaintenanceNote, new
        {
            order_id = "MO-20261222-001",
            note = "试运行正常",
        });
        Assert.Equal(AssistantActionOutcome.Executed, secondNote.Outcome);
        var secondChange = Assert.Single(_approver.Previews[^1].Changes);
        Assert.Equal("已更换轴承", secondChange.Before);
        Assert.Equal("已更换轴承；试运行正常", secondChange.After);
    }

    // ──────────── 验收 5：用户取消后数据库无变化 ────────────

    [Fact]
    public void Cancel_LeavesDatabaseUnchanged()
    {
        _approver.ApproveResult = false;

        var result = Run(AssistantActionPolicy.ToolCreateMaintenanceOrder, new
        {
            device = "设备A",
            title = "主轴异响",
        });

        Assert.Equal(AssistantActionOutcome.Cancelled, result.Outcome);
        Assert.False(result.DatabaseChanged);
        Assert.Null(result.RecordId);
        Assert.Contains("已取消", result.Message, StringComparison.Ordinal);
        Assert.Contains("数据库没有改动", result.Message, StringComparison.Ordinal);
        Assert.Single(_approver.Previews);
        Assert.Empty(_store.Snapshot().MaintenanceOrders);
        Assert.False(File.Exists(_store.FilePath));

        // 取消后允许重新发起，并且第一次成功创建只产生一条记录。
        _approver.ApproveResult = true;
        var retried = Run(AssistantActionPolicy.ToolCreateMaintenanceOrder, new
        {
            device = "设备A",
            title = "主轴异响",
        });
        Assert.Equal(AssistantActionOutcome.Executed, retried.Outcome);
        Assert.Single(_store.Snapshot().MaintenanceOrders);
    }

    // ──────────── 验收 6：用户重复确认不会重复创建工单 ────────────

    [Fact]
    public void RepeatedConfirmation_DoesNotDuplicateWorkOrders()
    {
        var args = new { device = "设备A", title = "主轴异响", description = "运行时异响" };
        var first = Run(AssistantActionPolicy.ToolCreateMaintenanceOrder, args);
        var second = Run(AssistantActionPolicy.ToolCreateMaintenanceOrder, args, now: Now.AddMinutes(1));

        Assert.Equal(AssistantActionOutcome.Executed, first.Outcome);
        Assert.Equal(AssistantActionOutcome.Duplicate, second.Outcome);
        Assert.False(second.DatabaseChanged);
        Assert.Equal(first.RecordId, second.RecordId);
        Assert.Single(_approver.Previews); // 第二次直接命中幂等，不再弹确认
        Assert.Single(_store.Snapshot().MaintenanceOrders);

        // 重新读取存储文件仍然只有一条（幂等键已持久化）。
        var reloaded = new AssistantActionStore(_settings);
        Assert.Single(reloaded.Snapshot().MaintenanceOrders);
        Assert.Equal("MO-20261222-001", reloaded.Snapshot().MaintenanceOrders[0].Id);
    }

    [Fact]
    public void RepeatedConfirmation_ApprovalService_ExecutesOnlyOnce()
    {
        var calls = 0;
        var preview = new AssistantActionPreview(
            "create_maintenance_order",
            AssistantActionLevel.L2,
            "创建维修工单",
            "设备A",
            "说明",
            [],
            "dedupe-approval-service");

        AssistantActionResult Body()
        {
            calls++;
            return new AssistantActionResult(AssistantActionOutcome.Executed, "已创建", "MO-1", true);
        }

        var first = _approvals.Execute(preview, Body, Now, UserRole.Engineer);
        var second = _approvals.Execute(preview, Body, Now.AddSeconds(5), UserRole.Engineer);

        Assert.Equal(1, calls);
        Assert.Equal(AssistantActionOutcome.Executed, first.Outcome);
        Assert.Equal(AssistantActionOutcome.Duplicate, second.Outcome);
        Assert.Equal("MO-1", second.RecordId);
    }

    [Fact]
    public void DuplicateWrites_DoNotCreateSecondRecord()
    {
        // 质量调查：同一设备同类待处理调查不重复创建。
        var investigation = new { device = "设备A", issue = "外观划伤", severity = "高" };
        var firstQuality = Run(AssistantActionPolicy.ToolCreateQualityInvestigation, investigation);
        var secondQuality = Run(AssistantActionPolicy.ToolCreateQualityInvestigation, investigation, now: Now.AddMinutes(5));
        Assert.Equal(AssistantActionOutcome.Executed, firstQuality.Outcome);
        Assert.Equal(AssistantActionOutcome.Duplicate, secondQuality.Outcome);
        Assert.Single(_store.Snapshot().QualityInvestigations);

        // 备注：相同内容重复提交只保留一条。
        var noteArgs = new { device = "设备B", note = "检查气路" };
        Assert.Equal(AssistantActionOutcome.Executed, Run(AssistantActionPolicy.ToolAddMaintenanceNote, noteArgs).Outcome);
        Assert.Equal(AssistantActionOutcome.Duplicate, Run(AssistantActionPolicy.ToolAddMaintenanceNote, noteArgs, now: Now.AddMinutes(5)).Outcome);
        Assert.Single(_store.Snapshot().MaintenanceNotes);

        // 跟进任务：相同任务不重复创建。
        var taskArgs = new { title = "复查主轴温度", device = "设备A", due_date = "2026-12-25" };
        Assert.Equal(AssistantActionOutcome.Executed, Run(AssistantActionPolicy.ToolCreateFollowupTask, taskArgs).Outcome);
        Assert.Equal(AssistantActionOutcome.Duplicate, Run(AssistantActionPolicy.ToolCreateFollowupTask, taskArgs, now: Now.AddMinutes(5)).Outcome);
        Assert.Single(_store.Snapshot().FollowupTasks);

        // 分析报告：相同标题与内容不重复保存。
        var reportArgs = new { title = "昨日 OEE 分析", content = "主要损失在 10:20 到 11:05。" };
        Assert.Equal(AssistantActionOutcome.Executed, Run(AssistantActionPolicy.ToolSaveAnalysisReport, reportArgs, UserRole.Operator).Outcome);
        Assert.Equal(AssistantActionOutcome.Duplicate, Run(AssistantActionPolicy.ToolSaveAnalysisReport, reportArgs, UserRole.Operator, Now.AddMinutes(5)).Outcome);
        Assert.Single(_store.Snapshot().AnalysisReports);
    }

    // ──────────── 验收 7：所有写入通过业务权限和状态校验 ────────────

    [Fact]
    public void Writes_EnforceRolePermissions()
    {
        var l2Tools = new[]
        {
            AssistantActionPolicy.ToolCreateMaintenanceOrder,
            AssistantActionPolicy.ToolAddMaintenanceNote,
            AssistantActionPolicy.ToolCreateQualityInvestigation,
            AssistantActionPolicy.ToolCreateFollowupTask,
        };
        foreach (var tool in l2Tools)
        {
            var denied = Run(tool, new { device = "设备A", title = "测试", note = "测试", issue = "测试", order_id = "MO-20261222-001" }, UserRole.Operator);
            Assert.Equal(AssistantActionOutcome.Forbidden, denied.Outcome);
            Assert.Contains("没有权限", denied.Message, StringComparison.Ordinal);
            Assert.False(denied.DatabaseChanged);
        }

        Assert.Empty(_approver.Previews);
        var snapshot = _store.Snapshot();
        Assert.Empty(snapshot.MaintenanceOrders);
        Assert.Empty(snapshot.MaintenanceNotes);
        Assert.Empty(snapshot.QualityInvestigations);
        Assert.Empty(snapshot.FollowupTasks);

        // L1 保存分析报告所有角色可用，自动执行且不弹确认。
        var saved = Run(AssistantActionPolicy.ToolSaveAnalysisReport, new
        {
            title = "班次分析",
            content = "当班合格率稳定。",
        }, UserRole.Operator);
        Assert.Equal(AssistantActionOutcome.Executed, saved.Outcome);
        Assert.True(saved.DatabaseChanged);
        Assert.Empty(_approver.Previews);
        Assert.Single(_store.Snapshot().AnalysisReports);
    }

    [Fact]
    public void Writes_EnforceStateAndInputValidation()
    {
        // 设备必须存在。
        var unknownDevice = Run(AssistantActionPolicy.ToolCreateMaintenanceOrder, new { device = "设备Z", title = "异响" });
        Assert.Equal(AssistantActionOutcome.Invalid, unknownDevice.Outcome);
        Assert.Contains("找不到设备", unknownDevice.Message, StringComparison.Ordinal);

        // 标题必填、优先级合法。
        var emptyTitle = Run(AssistantActionPolicy.ToolCreateMaintenanceOrder, new { device = "设备A", title = "  " });
        Assert.Equal(AssistantActionOutcome.Invalid, emptyTitle.Outcome);
        Assert.Contains("缺少标题", emptyTitle.Message, StringComparison.Ordinal);

        var badPriority = Run(AssistantActionPolicy.ToolCreateMaintenanceOrder, new { device = "设备A", title = "异响", priority = "超高" });
        Assert.Equal(AssistantActionOutcome.Invalid, badPriority.Outcome);
        Assert.Contains("优先级", badPriority.Message, StringComparison.Ordinal);

        // 备注必须指定工单或设备；工单必须存在且未关闭。
        var noTarget = Run(AssistantActionPolicy.ToolAddMaintenanceNote, new { note = "备注" });
        Assert.Equal(AssistantActionOutcome.Invalid, noTarget.Outcome);
        Assert.Contains("请提供维修工单号", noTarget.Message, StringComparison.Ordinal);

        var missingOrder = Run(AssistantActionPolicy.ToolAddMaintenanceNote, new { order_id = "MO-99999999-999", note = "备注" });
        Assert.Equal(AssistantActionOutcome.Invalid, missingOrder.Outcome);
        Assert.Contains("找不到维修工单", missingOrder.Message, StringComparison.Ordinal);

        _store.AddMaintenanceOrder(new MaintenanceOrderRecord
        {
            DeviceId = "dA",
            DeviceName = "设备A",
            Title = "已关闭工单",
            Status = "Closed",
            CreatedAt = Now,
        }, Now);
        var closedOrder = _store.Snapshot().MaintenanceOrders.Single();
        var closedNote = Run(AssistantActionPolicy.ToolAddMaintenanceNote, new { order_id = closedOrder.Id, note = "补记" });
        Assert.Equal(AssistantActionOutcome.Invalid, closedNote.Outcome);
        Assert.Contains("已关闭", closedNote.Message, StringComparison.Ordinal);
        Assert.Empty(_store.Snapshot().MaintenanceNotes);

        // 质量调查：问题必填、严重度合法。
        var missingIssue = Run(AssistantActionPolicy.ToolCreateQualityInvestigation, new { device = "设备A" });
        Assert.Equal(AssistantActionOutcome.Invalid, missingIssue.Outcome);
        Assert.Contains("缺少质量问题描述", missingIssue.Message, StringComparison.Ordinal);

        var badSeverity = Run(AssistantActionPolicy.ToolCreateQualityInvestigation, new { device = "设备A", issue = "划伤", severity = "致命" });
        Assert.Equal(AssistantActionOutcome.Invalid, badSeverity.Outcome);
        Assert.Contains("严重度", badSeverity.Message, StringComparison.Ordinal);

        // 跟进任务：标题必填、日期合法；支持「明天」。
        var missingTaskTitle = Run(AssistantActionPolicy.ToolCreateFollowupTask, new { description = "无标题" });
        Assert.Equal(AssistantActionOutcome.Invalid, missingTaskTitle.Outcome);
        Assert.Contains("缺少任务标题", missingTaskTitle.Message, StringComparison.Ordinal);

        var badDue = Run(AssistantActionPolicy.ToolCreateFollowupTask, new { title = "复查", due_date = "下周三" });
        Assert.Equal(AssistantActionOutcome.Invalid, badDue.Outcome);
        Assert.Contains("截止日期", badDue.Message, StringComparison.Ordinal);

        var tomorrow = Run(AssistantActionPolicy.ToolCreateFollowupTask, new { title = "复查", device = "设备A", due_date = "明天" });
        Assert.Equal(AssistantActionOutcome.Executed, tomorrow.Outcome);
        Assert.Equal("2026-12-23", _store.Snapshot().FollowupTasks.Single().DueDate);

        // 分析报告：标题与内容必填。
        var noReportTitle = Run(AssistantActionPolicy.ToolSaveAnalysisReport, new { content = "内容" });
        Assert.Equal(AssistantActionOutcome.Invalid, noReportTitle.Outcome);
        Assert.Contains("缺少报告标题", noReportTitle.Message, StringComparison.Ordinal);
        var noReportContent = Run(AssistantActionPolicy.ToolSaveAnalysisReport, new { title = "标题" });
        Assert.Equal(AssistantActionOutcome.Invalid, noReportContent.Outcome);
        Assert.Contains("缺少报告内容", noReportContent.Message, StringComparison.Ordinal);

        // 未知工具按 L3 拒绝。
        var unknownTool = Run("delete_everything", new { });
        Assert.Equal(AssistantActionOutcome.Forbidden, unknownTool.Outcome);

        // 直接向审批门提交 L3 操作同样被拒绝且不执行。
        var executed = false;
        var l3 = _approvals.Execute(
            new AssistantActionPreview("execute_sql", AssistantActionLevel.L3, "SQL", "audit_logs", "DELETE", []),
            () =>
            {
                executed = true;
                return new AssistantActionResult(AssistantActionOutcome.Executed, "done", null, true);
            },
            Now,
            UserRole.Admin);
        Assert.Equal(AssistantActionOutcome.Forbidden, l3.Outcome);
        Assert.False(executed);
    }

    [Fact]
    public void Writes_GenerateSequentialIds_AndPersist()
    {
        var first = Run(AssistantActionPolicy.ToolCreateMaintenanceOrder, new { device = "设备A", title = "异响一" });
        var second = Run(AssistantActionPolicy.ToolCreateMaintenanceOrder, new { device = "设备B", title = "异响二" });
        var quality = Run(AssistantActionPolicy.ToolCreateQualityInvestigation, new { device = "设备A", issue = "尺寸超差" });
        var task = Run(AssistantActionPolicy.ToolCreateFollowupTask, new { title = "跟踪尺寸" });
        var report = Run(AssistantActionPolicy.ToolSaveAnalysisReport, new { title = "日报", content = "结论" }, UserRole.Operator);

        Assert.Equal("MO-20261222-001", first.RecordId);
        Assert.Equal("MO-20261222-002", second.RecordId);
        Assert.Equal("QI-20261222-001", quality.RecordId);
        Assert.Equal("FT-20261222-001", task.RecordId);
        Assert.Equal("RP-20261222-001", report.RecordId);

        var snapshot = new AssistantActionStore(_settings).Snapshot();
        Assert.Equal(2, snapshot.MaintenanceOrders.Count);
        Assert.Single(snapshot.QualityInvestigations);
        Assert.Single(snapshot.FollowupTasks);
        Assert.Single(snapshot.AnalysisReports);
        Assert.Equal("设备B", snapshot.MaintenanceOrders[1].DeviceName);
        Assert.Equal("dA", snapshot.MaintenanceOrders[0].DeviceId);
        Assert.Equal("Engineer", snapshot.MaintenanceOrders[0].CreatedBy);
    }

    [Fact]
    public void Broker_RoutesBusinessTools_AndFollowsRoles()
    {
        var engineer = new AssistantToolBroker(null!, null!, new RoleAuth(UserRole.Engineer), actions: _service);
        var operatorBroker = new AssistantToolBroker(null!, null!, new RoleAuth(UserRole.Operator), actions: _service);

        Assert.Contains(engineer.Tools, tool => tool.Name == AssistantActionPolicy.ToolCreateMaintenanceOrder);
        Assert.Contains(engineer.Tools, tool => tool.Name == AssistantActionPolicy.ToolAddMaintenanceNote);
        Assert.Contains(engineer.Tools, tool => tool.Name == AssistantActionPolicy.ToolCreateQualityInvestigation);
        Assert.Contains(engineer.Tools, tool => tool.Name == AssistantActionPolicy.ToolSaveAnalysisReport);
        Assert.Contains(engineer.Tools, tool => tool.Name == AssistantActionPolicy.ToolCreateFollowupTask);

        // 操作员看不到需要审批的 L2 工具，但可以使用 L1 保存分析报告。
        Assert.DoesNotContain(operatorBroker.Tools, tool => tool.Name == AssistantActionPolicy.ToolCreateMaintenanceOrder);
        Assert.Contains(operatorBroker.Tools, tool => tool.Name == AssistantActionPolicy.ToolSaveAnalysisReport);

        var created = engineer.Execute(
            AssistantActionPolicy.ToolCreateMaintenanceOrder,
            "{\"device\":\"设备A\",\"title\":\"主轴异响\"}",
            Now, null, "给设备A创建维修工单", CancellationToken.None);
        Assert.Contains("已创建维修工单", created, StringComparison.Ordinal);
        Assert.Single(_store.Snapshot().MaintenanceOrders);

        var denied = operatorBroker.Execute(
            AssistantActionPolicy.ToolCreateMaintenanceOrder,
            "{\"device\":\"设备A\",\"title\":\"主轴异响\"}",
            Now, null, "创建维修工单", CancellationToken.None);
        Assert.Equal("没有权限查询这项。", denied);

        // 管理员直接调用通用写入也会被策略拦截（AI 默认只读）。
        var adminBroker = new AssistantToolBroker(null!, null!, new RoleAuth(UserRole.Admin), actions: _service);
        var forbidden = adminBroker.Execute(
            "execute_sql",
            "{\"database\":\"work_orders\",\"sql\":\"DELETE FROM WorkOrders WHERE Id = 1\"}",
            Now, null, "删除工单", CancellationToken.None);
        Assert.Contains("禁止 AI 直接执行", forbidden, StringComparison.Ordinal);
    }

    [Fact]
    public void Audit_RecordsApprovalFlow()
    {
        var fake = new RecordingAuditService();
        AuditLog.Initialize(fake, () => "tester");
        try
        {
            _approver.ApproveResult = false;
            Run(AssistantActionPolicy.ToolCreateMaintenanceOrder, new { device = "设备A", title = "异响" });
            var afterCancel = fake.Snapshot();
            Assert.Contains(afterCancel, item => item.Action == AssistantActionAuditService.ActionRequest);
            Assert.Contains(afterCancel, item => item.Action == AssistantActionAuditService.ActionCancel && !item.Succeeded);

            _approver.ApproveResult = true;
            Run(AssistantActionPolicy.ToolCreateMaintenanceOrder, new { device = "设备A", title = "异响" }, now: Now.AddMinutes(1));
            var afterApprove = fake.Snapshot();
            Assert.Contains(afterApprove, item => item.Action == AssistantActionAuditService.ActionApprove && item.Succeeded);
            var executed = afterApprove.Where(item => item.Action == AssistantActionAuditService.ActionExecute).ToList();
            Assert.Contains(executed, item => item.Succeeded && item.After != null && item.After.Contains("MO-20261222-001", StringComparison.Ordinal));

            // 重复确认记入重复拦截审计，不再写执行记录。
            Run(AssistantActionPolicy.ToolCreateMaintenanceOrder, new { device = "设备A", title = "异响" }, now: Now.AddMinutes(2));
            Assert.Contains(fake.Snapshot(), item => item.Action == AssistantActionAuditService.ActionDuplicate);
        }
        finally
        {
            AuditLog.ResetForTest();
        }
    }

    [Fact]
    public void ActionResults_AreAllowedLiterals_InAnswerValidation()
    {
        var store = new AssistantEvidenceStore();
        store.RegisterDevice("dA", "设备A");
        store.Add(new AssistantEvidence("E0001", "dA", AssistantMetric.Output, 1200, AssistantUnit.Piece,
            Now.Date, Now.Date.AddHours(1), "snapshot", Now));
        const string answer = "已创建设备A的维修工单 MO-20261222-001，今日产量 1200 件。";

        var without = AssistantAnswerValidator.Validate(answer, store, Now);
        Assert.False(without.IsValid);
        Assert.Contains(without.Violations, violation => violation.Kind == AssistantViolationKind.Fabricated);

        var withAction = AssistantAnswerValidator.Validate(answer, store, Now,
            allowedLiterals: ["已创建维修工单 MO-20261222-001（设备：设备A，事项：主轴异响），状态：待处理。"]);
        Assert.True(withAction.IsValid);
    }

    private AssistantActionResult Run(string tool, object args, UserRole role = UserRole.Engineer, DateTime? now = null)
        => _service.Execute(tool, JsonSerializer.Serialize(args), now ?? Now, null, role, CancellationToken.None);

    private sealed class RecordingApprover : IAssistantActionApprover
    {
        public bool ApproveResult { get; set; } = true;

        public List<AssistantActionPreview> Previews { get; } = [];

        public bool Approve(AssistantActionPreview preview)
        {
            Previews.Add(preview);
            return ApproveResult;
        }
    }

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

    private sealed class EchoSql : IAssistantSqlExecutor
    {
        public string Execute(string tool, string database, string sql, CancellationToken cancellationToken)
            => $"db={database};sql={sql}";
    }

    private sealed class RecordingAuditService : IAuditService
    {
        private readonly object _gate = new();
        private readonly List<(string Action, string? TargetType, string? TargetId, bool Succeeded, string? Detail, string? Operator, string? Before, string? After)> _items = [];

        public IReadOnlyList<(string Action, string? TargetType, string? TargetId, bool Succeeded, string? Detail, string? Operator, string? Before, string? After)> Snapshot()
        {
            lock (_gate)
                return _items.ToList();
        }

        public int DroppedCount => 0;

        public void Record(
            string action,
            string? targetType = null,
            string? targetId = null,
            bool succeeded = true,
            string? detail = null,
            string? operatorName = null,
            string? beforeJson = null,
            string? afterJson = null)
        {
            lock (_gate)
                _items.Add((action, targetType, targetId, succeeded, detail, operatorName, beforeJson, afterJson));
        }

        public (List<AuditEntry> Items, int Total) QueryPaged(
            DateTime from, DateTime to, string? operatorName, string? action, string? targetType, bool? succeeded, int page, int pageSize)
            => ([], 0);

        public (int Succeeded, int Failed) CountByResult(
            DateTime from, DateTime to, string? operatorName, string? action, string? targetType, bool? succeeded)
            => (0, 0);

        public (List<AuditEntry> Items, int Total) QueryAll(
            DateTime from, DateTime to, string? operatorName, string? action, string? targetType, bool? succeeded, int maxResults = 10000)
            => ([], 0);

        public int CleanupOldEntries(int retentionDays = 365) => 0;

        public AuditChainReport VerifyChain() => new(true, 0);
    }
}
