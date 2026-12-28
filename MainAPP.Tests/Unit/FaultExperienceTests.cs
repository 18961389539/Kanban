using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;
using MainAPP.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class FaultExperienceTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 11, 0, 0);
    private static readonly DateTime IncidentStart = new(2026, 12, 23, 10, 23, 1);

    private static readonly (double OffsetSeconds, string AlarmId, string AlarmName)[] StandardSequence =
    [
        (0, "A-FIX", "夹具伸出超时"),
        (2, "A-POS", "工件未到位"),
        (4, "A-ROBOT", "机器人等待超时"),
        (7, "A-STOP", "自动循环停止"),
    ];

    // ──────────── 自动采集：待确认案例 + 证据 + 历史相似统计 ────────────

    [Fact]
    public void AutoCapture_CreatesPendingCaseWithEvidenceAndSimilarStatistics()
    {
        using var fixture = new Fixture();
        fixture.SeedTwelveSimilarCases();
        fixture.SeedCase(new DateTime(2026, 8, 1, 9, 0, 0), "磁性开关位置异常", 18, "old");
        fixture.SeedCase(new DateTime(2026, 12, 10, 9, 0, 0), "供气压力不足", 12, "other-device",
            deviceId: "dev-press", deviceName: "冲压机1");
        fixture.SeedCase(new DateTime(2026, 12, 12, 9, 0, 0), "气压不足", 20, "other-alarm",
            firstOutId: "A-PRESS", firstOutName: "气压低报警", signature: "A-PRESS>A-PRESS2");
        fixture.AddIncident(IncidentStart);

        var report = fixture.Service.Analyze(Now, "ABB机器人工作站", null, null);

        Assert.NotNull(report.Case);
        Assert.Equal("", report.Problem);
        var current = report.Case!;
        Assert.Equal("FC-20261223-102301-dev-robot", current.CaseId);
        Assert.Equal("INC-dev-robot-20261223102301", current.IncidentId);
        Assert.Equal("customer-a", current.CustomerId);
        Assert.Equal("ABB机器人工作站", current.DeviceName);
        Assert.Equal("IRB 6700", current.DeviceModel);
        Assert.Equal("夹具伸出超时", current.FirstOutAlarmName);
        Assert.Equal("A-FIX>A-POS>A-ROBOT>A-STOP", current.IncidentSignature);
        // AI 自动生成的结论必须标记为待确认，不能直接成为正式维修经验
        Assert.Equal(FaultCaseStatus.Pending, current.Status);
        Assert.True(current.IsAiGenerated);
        Assert.Equal("Auto", current.Source);
        Assert.Equal("KV-0001", current.KnowledgeVersion);
        Assert.NotEmpty(current.AiConclusion);

        // 过去 3 个月内 12 次相似故障：7 次磁性开关位置异常、3 次供气压力不足、2 次电磁阀异常
        var stats = report.Statistics;
        Assert.Equal(90, stats.WindowDays);
        Assert.Equal(12, stats.SimilarCount);
        Assert.Equal(12, stats.ConfirmedCount);
        Assert.Equal(3, stats.Causes.Count);
        Assert.Equal(new FaultCauseCount("磁性开关位置异常", 7), stats.Causes[0]);
        Assert.Equal(new FaultCauseCount("供气压力不足", 3), stats.Causes[1]);
        Assert.Equal(new FaultCauseCount("电磁阀异常", 2), stats.Causes[2]);
        Assert.Equal(new DateTime(2026, 12, 15, 9, 0, 0), stats.LastOccurrenceAt);
        Assert.Equal(18, stats.LastRepairDurationMinutes);
        Assert.NotNull(stats.AverageRepairDurationMinutes);

        // 相似案例与相似关联表落库
        Assert.Equal(12, report.SimilarCases.Count);
        Assert.All(report.SimilarCases, item =>
        {
            Assert.True(item.DeviceMatch);
            Assert.Equal(1.0, item.Similarity, 3);
            Assert.NotEmpty(item.Reason);
        });
        var links = fixture.Store.GetSimilarityLinks(current.CaseId);
        Assert.Equal(12, links.Count);
        Assert.All(links, link =>
        {
            Assert.Equal(current.CaseId, link.CaseId);
            Assert.True(link.DeviceMatch);
            Assert.NotEmpty(link.Reason);
        });

        // 故障证据：报警、状态、产量变化、诊断、相似案例
        var evidence = report.Evidence;
        Assert.Contains(evidence, item => item.Type == FaultEvidenceType.Alarm && item.Description.Contains("夹具伸出超时"));
        Assert.Contains(evidence, item => item.Type == FaultEvidenceType.StatusTransition);
        Assert.Contains(evidence, item => item.Type == FaultEvidenceType.Production && item.Description.Contains("产量 10 件"));
        Assert.Contains(evidence, item => item.Type == FaultEvidenceType.Production && item.Description.Contains("下降 90%"));
        Assert.Contains(evidence, item => item.Type == FaultEvidenceType.Diagnosis);
        Assert.Contains(evidence, item => item.Type == FaultEvidenceType.SimilarCase && item.Description.Contains("12 次"));
        Assert.Equal(evidence.Count, fixture.Store.GetEvidence(current.CaseId).Count);

        // 输出与示例一致
        var text = AssistantFaultExperienceVocabulary.FormatReport(report);
        Assert.Contains("案例：FC-20261223-102301-dev-robot（状态：待确认）", text);
        Assert.Contains("当前故障与过去3个月内的12次「夹具伸出超时」相似。", text);
        Assert.Contains("已确认的历史维修记录中：", text);
        Assert.Contains("- 7次为磁性开关位置异常", text);
        Assert.Contains("- 3次为供气压力不足", text);
        Assert.Contains("- 2次为电磁阀异常", text);
        Assert.Contains("上次同类故障发生在12月15日，维修耗时18分钟。", text);
        Assert.Contains("排查建议：", text);
        Assert.Contains("故障证据：", text);
        Assert.Contains("当前状态为待确认", text);
        Assert.Contains("record_repair_result（case_id=FC-20261223-102301-dev-robot）", text);

        // 同一报警事件重复分析不重复建档
        var again = fixture.Service.Analyze(Now.AddMinutes(5), "ABB机器人工作站", null, null);
        Assert.Equal(current.CaseId, again.Case!.CaseId);
        Assert.Equal(16, fixture.Store.CountCases("customer-a"));
    }

    // ──────────── 待确认 → 记录措施/结果 → 验证恢复 → 正式维修经验 ────────────

    [Fact]
    public void AiConclusion_StaysPending_UntilRecoveryVerified_ThenBecomesFormalExperience()
    {
        using var fixture = new Fixture();
        fixture.SeedCase(new DateTime(2026, 12, 15, 9, 0, 0), "磁性开关位置异常", 18, "seed-confirmed");
        fixture.SeedCase(new DateTime(2026, 12, 20, 9, 0, 0), "电磁阀异常", 10, "seed-pending", status: FaultCaseStatus.Pending);
        fixture.AddIncident(IncidentStart);

        var report = fixture.Service.Analyze(Now, "ABB机器人工作站", null, null);
        var current = report.Case!;
        // 待确认的 AI 案例即使写了原因也不计入正式原因分布
        Assert.Equal(2, report.Statistics.SimilarCount);
        Assert.Equal(1, report.Statistics.ConfirmedCount);
        Assert.Equal(new FaultCauseCount("磁性开关位置异常", 1), Assert.Single(report.Statistics.Causes));
        Assert.Equal(FaultCaseStatus.Pending, current.Status);
        Assert.NotEmpty(current.AiSuggestedCause);

        // 记录维修措施：L1 落库，案例仍为待确认
        var action = fixture.Service.RecordRepairAction(current.CaseId, null, null, "检查夹具磁性开关位置", "张工", 10, null, UserRole.Engineer, Now.AddMinutes(5));
        Assert.True(action.Success, action.Message);
        Assert.Equal(current.CaseId, action.Action!.CaseId);
        Assert.Contains("已为案例", action.Message);
        Assert.Equal(FaultCaseStatus.Pending, fixture.Store.GetCase("customer-a", current.CaseId)!.Status);

        // 设备尚未恢复：记录结果但仍保持待确认，知识版本不升级
        var pendingResult = fixture.Service.RecordRepairResult(current.CaseId, null, null, "磁性开关位置异常", "调整磁性开关位置", false, 12, null, UserRole.Engineer, Now.AddMinutes(10));
        Assert.True(pendingResult.Success, pendingResult.Message);
        Assert.Contains("保持待确认", pendingResult.Message);
        var stillPending = fixture.Store.GetCase("customer-a", current.CaseId)!;
        Assert.Equal(FaultCaseStatus.Pending, stillPending.Status);
        Assert.Equal("KV-0001", stillPending.KnowledgeVersion);
        Assert.Equal("KV-0001", fixture.Store.CurrentKnowledgeVersion());

        // 验证设备恢复：案例转为已确认，知识版本升级，写入正式经验
        var confirmAt = Now.AddMinutes(20);
        var confirmed = fixture.Service.RecordRepairResult(current.CaseId, null, null, "磁性开关位置异常", "更换磁性开关并调整感应位置", true, 18, "更换后试运行正常", UserRole.Engineer, confirmAt);
        Assert.True(confirmed.Success, confirmed.Message);
        Assert.Contains("正式维修经验", confirmed.Message);
        Assert.Contains("KV-0002", confirmed.Message);

        var stored = fixture.Store.GetCase("customer-a", current.CaseId)!;
        Assert.Equal(FaultCaseStatus.Confirmed, stored.Status);
        Assert.Equal("磁性开关位置异常", stored.ActualCause);
        Assert.Equal("更换磁性开关并调整感应位置", stored.Solution);
        Assert.Equal(18, stored.RepairDurationMinutes);
        Assert.Equal(confirmAt, stored.ConfirmedAt);
        Assert.Equal("Engineer", stored.ConfirmedBy);
        Assert.Equal("KV-0002", stored.KnowledgeVersion);
        Assert.Equal("KV-0002", fixture.Store.CurrentKnowledgeVersion());

        var versions = fixture.Store.GetKnowledgeVersions();
        Assert.Equal(2, versions.Count);
        Assert.Equal("KV-0001", versions[0].Version);
        Assert.Equal("KV-0002", versions[1].Version);
        Assert.Equal(AssistantFaultExperienceVocabulary.VersionConfirmKind, versions[1].Kind);
        Assert.Contains(current.CaseId, versions[1].Summary);
        Assert.Equal(2, versions[1].CaseCount);

        var results = fixture.Store.GetRepairResults(current.CaseId);
        Assert.Equal(2, results.Count);
        Assert.True(results[^1].RecoveryVerified);
        Assert.Equal(1, fixture.Store.GetRepairActions(current.CaseId).Count);

        // 新故障发生时，刚才确认的案例已成为正式经验参与统计
        var nextStart = new DateTime(2026, 12, 24, 9, 0, 0);
        fixture.AddIncident(nextStart);
        var next = fixture.Service.Analyze(Now.AddDays(1), "ABB机器人工作站", null, null);
        Assert.NotEqual(current.CaseId, next.Case!.CaseId);
        Assert.Equal(3, next.Statistics.SimilarCount);
        Assert.Equal(2, next.Statistics.ConfirmedCount);
        Assert.Equal(new FaultCauseCount("磁性开关位置异常", 2), Assert.Single(next.Statistics.Causes));
        Assert.Equal(18, next.Statistics.LastRepairDurationMinutes);
    }

    // ──────────── 相似度：时间窗、设备、首发报警过滤 ────────────

    [Fact]
    public void Similarity_FiltersByWindowDeviceAndFirstOut()
    {
        using var fixture = new Fixture();
        fixture.SeedCase(new DateTime(2026, 12, 15, 9, 0, 0), "磁性开关位置异常", 18, "in-window");
        fixture.SeedCase(new DateTime(2026, 12, 20, 9, 0, 0), "电磁阀异常", 10, "in-window-pending", status: FaultCaseStatus.Pending);
        fixture.SeedCase(new DateTime(2026, 8, 1, 9, 0, 0), "磁性开关位置异常", 18, "too-old");
        fixture.SeedCase(new DateTime(2026, 12, 10, 9, 0, 0), "供气压力不足", 12, "other-device",
            deviceId: "dev-press", deviceName: "冲压机1");
        fixture.SeedCase(new DateTime(2026, 12, 12, 9, 0, 0), "气压不足", 20, "other-alarm",
            firstOutId: "A-PRESS", firstOutName: "气压低报警", signature: "A-PRESS>A-PRESS2");
        fixture.AddIncident(IncidentStart);

        var report = fixture.Service.Analyze(Now, "ABB机器人工作站", null, null);

        Assert.Equal(2, report.Statistics.SimilarCount);
        Assert.Equal(1, report.Statistics.ConfirmedCount);
        Assert.Equal(new FaultCauseCount("磁性开关位置异常", 1), Assert.Single(report.Statistics.Causes));
        Assert.Equal(2, report.SimilarCases.Count);
        Assert.DoesNotContain(report.SimilarCases, item => item.Case.CaseId.Contains("too-old"));
        Assert.DoesNotContain(report.SimilarCases, item => item.Case.CaseId.Contains("other-device"));
        Assert.DoesNotContain(report.SimilarCases, item => item.Case.CaseId.Contains("other-alarm"));
        Assert.Equal(2, fixture.Store.GetSimilarityLinks(report.Case!.CaseId).Count);

        // 相似度算法：同设备 + 首发 + 序列（0.45 + 0.35 + 0.20）
        var calculator = new FaultSimilarityCalculator();
        var target = new FaultCaseRecord
        {
            DeviceId = "dev-robot",
            DeviceName = "ABB机器人工作站",
            FirstOutAlarmId = "A-FIX",
            FirstOutAlarmName = "夹具伸出超时",
            IncidentSignature = "A-FIX>A-POS>A-ROBOT>A-STOP",
        };
        var identical = calculator.Compare(target, target);
        Assert.Equal(1.0, identical.Similarity, 3);
        Assert.True(identical.DeviceMatch);
        Assert.True(identical.FirstOutMatch);

        var sameDeviceFirstOut = calculator.Compare(target, target with { IncidentSignature = "A-OTHER" });
        Assert.Equal(0.8, sameDeviceFirstOut.Similarity, 3);
        Assert.Contains("同设备且首发报警相同", sameDeviceFirstOut.Reason);

        var sameDeviceOtherAlarm = calculator.Compare(target, target with { FirstOutAlarmId = "A-PRESS", FirstOutAlarmName = "气压低报警", IncidentSignature = "A-PRESS" });
        Assert.Equal(0.45, sameDeviceOtherAlarm.Similarity, 3);
        Assert.False(sameDeviceOtherAlarm.FirstOutMatch);

        var otherDevice = calculator.Compare(target, target with { DeviceId = "dev-press", DeviceName = "冲压机1" });
        Assert.Equal(0.55, otherDevice.Similarity, 3);
        Assert.False(otherDevice.DeviceMatch);

        // 阈值 0.6：同设备且首发报警相同 / 同设备且序列高度相似才算相似
        var threshold = fixture.Service.Options.MinSimilarity;
        Assert.True(sameDeviceFirstOut.Similarity >= threshold);
        Assert.True(sameDeviceOtherAlarm.Similarity < threshold);
        Assert.True(otherDevice.Similarity < threshold);
    }

    // ──────────── 表结构与维修措施 / 结果 / 反馈落库 ────────────

    [Fact]
    public void Store_CreatesSuggestedTables_AndPersistsActionsResultsFeedback()
    {
        using var fixture = new Fixture();
        using (var connection = new SqliteConnection($"Data Source={fixture.Store.DatabasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
            var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                tables.Add(reader.GetString(0));
            foreach (var expected in new[]
            {
                "AI_FaultCases", "AI_FaultEvidence", "AI_RepairActions", "AI_RepairResults",
                "AI_CaseFeedback", "AI_CaseSimilarity", "AI_KnowledgeVersion",
            })
                Assert.Contains(expected, tables);
        }

        fixture.AddIncident(IncidentStart);
        var report = fixture.Service.Analyze(Now, "ABB机器人工作站", null, null);
        var caseId = report.Case!.CaseId;

        var first = fixture.Service.RecordRepairAction(caseId, null, null, "断电检查夹具电磁阀", "李工", 5, "先确认气源", UserRole.Engineer, Now.AddMinutes(5));
        var second = fixture.Service.RecordRepairAction(caseId, null, null, "更换磁性开关", "张工", 13, null, UserRole.Engineer, Now.AddMinutes(18));
        Assert.True(first.Success && second.Success);
        Assert.Equal(2, fixture.Store.GetRepairActions(caseId).Count);
        Assert.Equal("张工", fixture.Store.GetRepairActions(caseId)[1].Technician);
        Assert.Equal(13, fixture.Store.GetRepairActions(caseId)[1].DurationMinutes);

        var result = fixture.Service.RecordRepairResult(caseId, null, null, "磁性开关位置异常", "更换磁性开关并调整位置", true, 18, "试运行正常", UserRole.Engineer, Now.AddMinutes(25));
        Assert.True(result.Success, result.Message);
        var storedResults = fixture.Store.GetRepairResults(caseId);
        var storedResult = Assert.Single(storedResults);
        Assert.Equal("磁性开关位置异常", storedResult.ActualCause);
        Assert.Equal("更换磁性开关并调整位置", storedResult.Solution);
        Assert.True(storedResult.RecoveryVerified);
        Assert.Equal(18, storedResult.DowntimeMinutes);
        Assert.Equal("Engineer", storedResult.RepairedBy);

        var feedback = fixture.Service.SubmitFeedback(caseId, null, null, CaseFeedbackVerdict.WrongCause, "实际是磁性开关松动，不是电磁阀", UserRole.Operator, Now.AddMinutes(30));
        Assert.True(feedback.Success, feedback.Message);
        var storedFeedback = Assert.Single(fixture.Store.GetFeedback(caseId));
        Assert.Equal(CaseFeedbackVerdict.WrongCause, storedFeedback.Verdict);
        Assert.Contains("磁性开关松动", storedFeedback.Comment);
        Assert.Equal("Operator", storedFeedback.SubmittedBy);

        Assert.Equal(2, fixture.Store.GetKnowledgeVersions().Count);
        Assert.True(fixture.Store.CountCases("customer-a", FaultCaseStatus.Confirmed) == 1);
        Assert.True(fixture.Store.CountCases("customer-a", FaultCaseStatus.Pending) == 0);
    }

    // ──────────── AI 工具与权限 ────────────

    [Fact]
    public void Broker_FaultExperienceTools_ReturnExampleSummaryAndRespectRoles()
    {
        using var fixture = new Fixture();
        fixture.SeedTwelveSimilarCases();
        fixture.AddIncident(IncidentStart);
        var manualPath = fixture.WriteSourceFile("机械使用手册.md",
            "# 机械使用手册\n## 夹具维护\n夹具伸出超时通常由电磁阀卡滞或磁性开关位置异常引起，应检查磁性开关位置和供气压力。\n");
        var imported = fixture.Knowledge.Import(new KnowledgeImportRequest(manualPath, "customer-a", "机械使用手册", KnowledgeDocType.MechanicalManual, "ABB机器人工作站", "IRB 6700", "V2.0"), Now);
        Assert.True(imported.Success, imported.Message);

        var approvals = new FakeApprover();
        var audit = new AssistantActionAuditService();
        var actions = new AssistantActionService(
            new AssistantActionStore(fixture.Settings),
            new AssistantActionApprovalService(approvals, audit),
            audit,
            fixture.Devices,
            fixture.Analyzer,
            null,
            fixture.Knowledge,
            fixture.Service);
        var operatorBroker = new AssistantToolBroker(
            null!, null!, new RoleAuth(UserRole.Operator),
            actions: actions, diagnosis: fixture.Analyzer, knowledge: fixture.Knowledge, faultExperience: fixture.Service);
        var engineerBroker = new AssistantToolBroker(
            null!, null!, new RoleAuth(UserRole.Engineer),
            actions: actions, diagnosis: fixture.Analyzer, knowledge: fixture.Knowledge, faultExperience: fixture.Service);

        // 角色可见性与分级
        var operatorTools = AssistantToolCatalog.ForRole(UserRole.Operator).Select(tool => tool.Name).ToList();
        Assert.Contains(AssistantActionPolicy.ToolQueryFaultExperience, operatorTools);
        Assert.Contains(AssistantActionPolicy.ToolListFaultCases, operatorTools);
        Assert.Contains(AssistantActionPolicy.ToolSubmitCaseFeedback, operatorTools);
        Assert.DoesNotContain(AssistantActionPolicy.ToolRecordRepairAction, operatorTools);
        Assert.DoesNotContain(AssistantActionPolicy.ToolRecordRepairResult, operatorTools);
        var engineerTools = AssistantToolCatalog.ForRole(UserRole.Engineer).Select(tool => tool.Name).ToList();
        Assert.Contains(AssistantActionPolicy.ToolRecordRepairAction, engineerTools);
        Assert.Contains(AssistantActionPolicy.ToolRecordRepairResult, engineerTools);
        Assert.Equal(AssistantActionLevel.L0, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolQueryFaultExperience));
        Assert.Equal(AssistantActionLevel.L0, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolListFaultCases));
        Assert.Equal(AssistantActionLevel.L1, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolRecordRepairAction));
        Assert.Equal(AssistantActionLevel.L1, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolRecordRepairResult));
        Assert.Equal(AssistantActionLevel.L1, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolSubmitCaseFeedback));

        // 操作工查询当前故障：自动建档并输出与示例一致的统计、建议和相关手册
        var text = operatorBroker.Execute(
            AssistantActionPolicy.ToolQueryFaultExperience,
            JsonSerializer.Serialize(new { device = "这台" }),
            Now,
            "ABB机器人工作站",
            "这台设备报警了，以前是怎么修的",
            CancellationToken.None);
        Assert.Contains("当前故障与过去3个月内的12次「夹具伸出超时」相似。", text);
        Assert.Contains("- 7次为磁性开关位置异常", text);
        Assert.Contains("- 3次为供气压力不足", text);
        Assert.Contains("- 2次为电磁阀异常", text);
        Assert.Contains("上次同类故障发生在12月15日，维修耗时18分钟。", text);
        Assert.Contains("状态：待确认", text);
        Assert.Contains("相关手册：", text);
        Assert.Contains("机械使用手册.md", text);
        Assert.Contains("章节：机械使用手册 / 夹具维护", text);
        Assert.Contains("排查建议：", text);
        Assert.Contains("故障证据：", text);

        var current = fixture.Store.QueryCases("customer-a").Single(item => item.IncidentId == "INC-dev-robot-20261223102301");
        Assert.Equal(FaultCaseStatus.Pending, current.Status);
        // 相关手册同时作为证据落库
        Assert.Contains(fixture.Store.GetEvidence(current.CaseId), item => item.Type == FaultEvidenceType.Manual && item.Description.Contains("机械使用手册"));

        // 操作工不能记录维修结果
        var denied = operatorBroker.Execute(
            AssistantActionPolicy.ToolRecordRepairResult,
            JsonSerializer.Serialize(new { case_id = current.CaseId, cause = "磁性开关位置异常", solution = "更换磁性开关" }),
            Now.AddMinutes(1),
            null,
            "记录维修结果",
            CancellationToken.None);
        Assert.Contains("没有权限", denied);
        Assert.Equal(FaultCaseStatus.Pending, fixture.Store.GetCase("customer-a", current.CaseId)!.Status);

        // 工程师记录维修措施与维修结果
        var actionText = engineerBroker.Execute(
            AssistantActionPolicy.ToolRecordRepairAction,
            JsonSerializer.Serialize(new { case_id = current.CaseId, action = "更换夹具磁性开关并调整位置", technician = "张工", duration_minutes = 15 }),
            Now.AddMinutes(5),
            null,
            "记录维修措施",
            CancellationToken.None);
        Assert.Contains("已为案例", actionText);
        Assert.Contains("更换夹具磁性开关并调整位置", actionText);
        Assert.Single(fixture.Store.GetRepairActions(current.CaseId));

        var resultText = engineerBroker.Execute(
            AssistantActionPolicy.ToolRecordRepairResult,
            JsonSerializer.Serialize(new { case_id = current.CaseId, cause = "磁性开关位置异常", solution = "更换磁性开关并重新调整感应位置", recovered = true, downtime_minutes = 18 }),
            Now.AddMinutes(20),
            null,
            "设备已恢复，记录实际原因",
            CancellationToken.None);
        Assert.Contains("正式维修经验", resultText);
        Assert.Contains("KV-0002", resultText);
        var confirmed = fixture.Store.GetCase("customer-a", current.CaseId)!;
        Assert.Equal(FaultCaseStatus.Confirmed, confirmed.Status);
        Assert.Equal("磁性开关位置异常", confirmed.ActualCause);

        // 目录按状态筛选；操作工可提交反馈
        var listText = operatorBroker.Execute(
            AssistantActionPolicy.ToolListFaultCases,
            JsonSerializer.Serialize(new { status = "已确认" }),
            Now.AddMinutes(21),
            null,
            "已确认的维修案例",
            CancellationToken.None);
        Assert.Contains("故障案例（客户：customer-a", listText);
        Assert.Contains(current.CaseId, listText);
        Assert.Contains("已确认", listText);
        Assert.Contains("磁性开关位置异常", listText);

        var feedbackText = operatorBroker.Execute(
            AssistantActionPolicy.ToolSubmitCaseFeedback,
            JsonSerializer.Serialize(new { case_id = current.CaseId, verdict = "有帮助", comment = "建议准确" }),
            Now.AddMinutes(22),
            null,
            "这个建议有帮助",
            CancellationToken.None);
        Assert.Contains("已记录对案例", feedbackText);
        Assert.Contains("有帮助", feedbackText);
        var feedback = Assert.Single(fixture.Store.GetFeedback(current.CaseId));
        Assert.Equal(CaseFeedbackVerdict.Helpful, feedback.Verdict);
        Assert.Equal("Operator", feedback.SubmittedBy);
    }

    // ──────────── 校验与错误提示 ────────────

    [Fact]
    public void InvalidInputs_ReturnClearMessages()
    {
        using var fixture = new Fixture();
        fixture.AddIncident(IncidentStart);
        var report = fixture.Service.Analyze(Now, "ABB机器人工作站", null, null);
        var caseId = report.Case!.CaseId;
        var audit = new AssistantActionAuditService();
        var actions = new AssistantActionService(
            new AssistantActionStore(fixture.Settings),
            new AssistantActionApprovalService(new FakeApprover(), audit),
            audit,
            fixture.Devices,
            fixture.Analyzer,
            null,
            fixture.Knowledge,
            fixture.Service);
        var engineerBroker = new AssistantToolBroker(
            null!, null!, new RoleAuth(UserRole.Engineer),
            actions: actions, diagnosis: fixture.Analyzer, knowledge: fixture.Knowledge, faultExperience: fixture.Service);

        string Run(string tool, object args) => engineerBroker.Execute(
            tool, JsonSerializer.Serialize(args), Now, null, "测试", CancellationToken.None);

        Assert.Contains("需要填写实际故障原因", Run(AssistantActionPolicy.ToolRecordRepairResult, new { case_id = caseId, solution = "更换磁性开关" }));
        Assert.Contains("需要填写解决方法", Run(AssistantActionPolicy.ToolRecordRepairResult, new { case_id = caseId, cause = "磁性开关位置异常" }));
        Assert.Contains("维修耗时必须是", Run(AssistantActionPolicy.ToolRecordRepairResult, new { case_id = caseId, cause = "磁性开关位置异常", solution = "更换磁性开关", downtime_minutes = "abc" }));
        Assert.Contains("恢复验证只能是 true 或 false", Run(AssistantActionPolicy.ToolRecordRepairResult, new { case_id = caseId, cause = "磁性开关位置异常", solution = "更换磁性开关", recovered = "maybe" }));
        Assert.Contains("没有找到故障案例", Run(AssistantActionPolicy.ToolRecordRepairResult, new { case_id = "FC-NOT-EXIST", cause = "x", solution = "y" }));
        Assert.Contains("需要填写维修措施", Run(AssistantActionPolicy.ToolRecordRepairAction, new { case_id = caseId }));
        Assert.Contains("没有待处理的故障案例", Run(AssistantActionPolicy.ToolRecordRepairAction, new { device = "冲压机1", action = "检查" }));
        Assert.Contains("反馈结论", Run(AssistantActionPolicy.ToolSubmitCaseFeedback, new { case_id = caseId, verdict = "乱写" }));
        Assert.Contains("案例状态", Run(AssistantActionPolicy.ToolListFaultCases, new { status = "乱写" }));

        // 没有报警事件时给出明确说明
        using var empty = new Fixture();
        var emptyReport = empty.Service.Analyze(Now, "ABB机器人工作站", null, null);
        Assert.Null(emptyReport.Case);
        Assert.Contains("没有报警事件", AssistantFaultExperienceVocabulary.FormatReport(emptyReport));
    }

    // ──────────── 客户隔离 ────────────

    [Fact]
    public void Customers_AreIsolated()
    {
        using var fixture = new Fixture();
        fixture.SeedTwelveSimilarCases(customerId: "customer-b");
        fixture.AddIncident(IncidentStart);

        var reportA = fixture.Service.Analyze(Now, "ABB机器人工作站", null, null);
        Assert.Equal(0, reportA.Statistics.SimilarCount);
        Assert.Empty(reportA.SimilarCases);
        Assert.Contains("过去3个月内没有找到与「夹具伸出超时」相似的历史故障。", AssistantFaultExperienceVocabulary.FormatReport(reportA));
        Assert.Contains("已确认的历史维修记录中暂无同类原因。", AssistantFaultExperienceVocabulary.FormatReport(reportA));

        var serviceB = new FaultExperienceService(fixture.Store, fixture.History, fixture.Analyzer, fixture.Devices, null, null, "customer-b");
        var casesB = serviceB.ListCases(null, null, null, Now);
        Assert.Equal(12, casesB.Count);
        Assert.All(casesB, item => Assert.Equal("customer-b", item.CustomerId));
        Assert.Single(fixture.Service.ListCases(null, null, null, Now));
    }

    [Fact]
    public void SaveFromDiagnosis_PersistsConfirmedCase_AndMatchesFutureDiagnosis()
    {
        using var fixture = new Fixture();
        fixture.AddIncident(IncidentStart);

        var report = fixture.Analyzer.Analyze(Now, "ABB机器人工作站", null, null);
        Assert.NotNull(report.Incident);

        var saved = fixture.Service.SaveFromDiagnosis(
            report,
            "夹具气缸磁性开关松动",
            "紧固磁性开关并重新示教限位",
            Now);

        Assert.NotNull(saved);
        Assert.Equal(FaultCaseStatus.Confirmed, saved!.Status);
        Assert.Equal("夹具气缸磁性开关松动", saved.ActualCause);

        // 新增另一次更晚的同类故障事件，诊断应能检索到刚才沉淀的案例
        fixture.AddIncident(IncidentStart.AddHours(2));
        var reportLater = fixture.Analyzer.Analyze(Now.AddHours(3), "ABB机器人工作站", null, null);
        var matches = fixture.Service.FindSimilarForDiagnosis(reportLater);
        Assert.NotEmpty(matches);
        Assert.Contains(matches, m => m.Case.CaseId == saved.CaseId);
    }

    // ──────────── 测试夹具 ────────────

    private sealed class Fixture : IDisposable
    {
        private readonly string _configDirectory;
        private readonly string _sourceDirectory;

        public Fixture()
        {
            _configDirectory = "KanbanFaultExpTests_" + Guid.NewGuid().ToString("N");
            Settings = new AppSettings { ConfigDirectory = _configDirectory };
            History = new InMemoryHistoryService();
            Devices = new DeviceRepository(Settings);
            Device = new Device { Id = "dev-robot", Name = "ABB机器人工作站", MachineType = "IRB 6700", TargetCycle = 300 };
            OtherDevice = new Device { Id = "dev-press", Name = "冲压机1", MachineType = "JH21-160", TargetCycle = 300 };
            Devices.Devices.Add(Device);
            Devices.Devices.Add(OtherDevice);
            Store = new FaultCaseStore(Settings);
            Analyzer = new RootCauseAnalyzer(History, Devices, null, Settings);
            KnowledgeStore = new KnowledgeStore(Settings);
            Knowledge = new KnowledgeBaseService(KnowledgeStore, "customer-a");
            Service = new FaultExperienceService(Store, History, Analyzer, Devices, Knowledge, null, "customer-a");
            _sourceDirectory = Path.Combine(AppSettings.DataRoot, _configDirectory, "sources");
            Directory.CreateDirectory(_sourceDirectory);
        }

        public AppSettings Settings { get; }
        public InMemoryHistoryService History { get; }
        public DeviceRepository Devices { get; }
        public Device Device { get; }
        public Device OtherDevice { get; }
        public FaultCaseStore Store { get; }
        public RootCauseAnalyzer Analyzer { get; }
        public KnowledgeStore KnowledgeStore { get; }
        public KnowledgeBaseService Knowledge { get; }
        public FaultExperienceService Service { get; }

        public string WriteSourceFile(string name, string content)
        {
            var path = Path.Combine(_sourceDirectory, name);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }

        public void AddIncident(
            DateTime start,
            string firstOutId = "A-FIX",
            string firstOutName = "夹具伸出超时",
            string deviceId = "dev-robot",
            string deviceName = "ABB机器人工作站",
            bool withProduction = true)
        {
            foreach (var (offset, id, name) in StandardSequence)
            {
                var alarmId = offset == 0 ? firstOutId : id;
                var alarmName = offset == 0 ? firstOutName : name;
                History.AlarmEvents.Add(new AlarmEventRecord
                {
                    DeviceId = deviceId,
                    DeviceName = deviceName,
                    AlarmId = alarmId,
                    AlarmName = alarmName,
                    PlcAddress = "M100",
                    EventType = AlarmEventType.Triggered,
                    EventTime = start.AddSeconds(offset),
                    ShiftName = "白班",
                });
            }
            History.StatusTransitions.Add(new StatusTransitionRecord
            {
                DeviceId = deviceId,
                DeviceName = deviceName,
                PreviousState = 1,
                CurrentState = 2,
                EventTime = start,
                ShiftName = "白班",
            });
            History.AlarmEvents.Add(new AlarmEventRecord
            {
                DeviceId = deviceId,
                DeviceName = deviceName,
                AlarmId = firstOutId,
                AlarmName = firstOutName,
                PlcAddress = "M100",
                EventType = AlarmEventType.Recovered,
                EventTime = start.AddSeconds(30),
                ShiftName = "白班",
            });
            History.StatusTransitions.Add(new StatusTransitionRecord
            {
                DeviceId = deviceId,
                DeviceName = deviceName,
                PreviousState = 2,
                CurrentState = 1,
                EventTime = start.AddSeconds(35),
                ShiftName = "白班",
            });
            if (withProduction)
            {
                AddProduction(deviceId, deviceName, start.AddMinutes(-5), 0);
                AddProduction(deviceId, deviceName, start.AddMinutes(-1), 100);
                AddProduction(deviceId, deviceName, start.AddMinutes(1), 100);
                AddProduction(deviceId, deviceName, start.AddMinutes(4), 110);
            }
        }

        public void AddProduction(string deviceId, string deviceName, DateTime time, int ok)
        {
            History.ProductionLogs.Add(new ProductionLog
            {
                DeviceId = deviceId,
                DeviceName = deviceName,
                ShiftName = "白班",
                OkProduction = ok,
                NgProduction = 0,
                StatusWord = 0,
                Timestamp = time,
            });
        }

        public void SeedTwelveSimilarCases(string customerId = "customer-a")
        {
            var items = new (string Cause, int Duration, DateTime At)[]
            {
                ("磁性开关位置异常", 18, new DateTime(2026, 12, 15, 9, 0, 0)),
                ("磁性开关位置异常", 15, new DateTime(2026, 12, 8, 10, 0, 0)),
                ("磁性开关位置异常", 22, new DateTime(2026, 12, 2, 14, 0, 0)),
                ("磁性开关位置异常", 20, new DateTime(2026, 11, 25, 8, 30, 0)),
                ("磁性开关位置异常", 17, new DateTime(2026, 11, 18, 16, 0, 0)),
                ("磁性开关位置异常", 19, new DateTime(2026, 11, 10, 11, 0, 0)),
                ("磁性开关位置异常", 16, new DateTime(2026, 11, 3, 9, 30, 0)),
                ("供气压力不足", 12, new DateTime(2026, 10, 27, 13, 0, 0)),
                ("供气压力不足", 14, new DateTime(2026, 10, 18, 10, 0, 0)),
                ("供气压力不足", 11, new DateTime(2026, 10, 9, 15, 0, 0)),
                ("电磁阀异常", 25, new DateTime(2026, 9, 30, 9, 0, 0)),
                ("电磁阀异常", 28, new DateTime(2026, 9, 26, 9, 0, 0)),
            };
            for (var i = 0; i < items.Length; i++)
            {
                var (cause, duration, at) = items[i];
                SeedCase(at, cause, duration, "sim" + i.ToString("00", CultureInfo.InvariantCulture), customerId: customerId);
            }
        }

        public FaultCaseRecord SeedCase(
            DateTime occurredAt,
            string cause,
            int? durationMinutes,
            string suffix,
            string firstOutId = "A-FIX",
            string firstOutName = "夹具伸出超时",
            string deviceId = "dev-robot",
            string deviceName = "ABB机器人工作站",
            FaultCaseStatus status = FaultCaseStatus.Confirmed,
            string signature = "A-FIX>A-POS>A-ROBOT>A-STOP",
            string customerId = "customer-a")
        {
            var record = new FaultCaseRecord
            {
                CaseId = "FC-SEED-" + suffix,
                CustomerId = customerId,
                DeviceId = deviceId,
                DeviceName = deviceName,
                IncidentId = "INC-" + deviceId + "-" + occurredAt.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
                IncidentSignature = signature,
                FirstOutAlarmId = firstOutId,
                FirstOutAlarmName = firstOutName,
                Status = status,
                Source = "Manual",
                IsAiGenerated = false,
                ActualCause = cause,
                Solution = "更换部件并调整",
                RepairDurationMinutes = durationMinutes,
                OccurredAt = occurredAt,
                EndedAt = occurredAt,
                CreatedAt = occurredAt,
                UpdatedAt = occurredAt,
                ConfirmedAt = status == FaultCaseStatus.Confirmed ? occurredAt : null,
                ConfirmedBy = status == FaultCaseStatus.Confirmed ? "Engineer" : "",
                KnowledgeVersion = "KV-0001",
            };
            Store.AddCase(record, [], []);
            return record;
        }

        public void Dispose()
        {
            var root = Path.Combine(AppSettings.DataRoot, _configDirectory);
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed class FakeApprover : IAssistantActionApprover
    {
        public bool Result { get; set; } = true;

        public bool Approve(AssistantActionPreview preview) => Result;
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
}
