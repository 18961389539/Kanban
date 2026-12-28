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

/// <summary>
/// P0-05 报警根因分析回归测试：覆盖报警事件聚类、首发报警识别、故障事件时间轴、
/// 候选原因证据绑定、已确认原因与推测原因区分、证据不足返回无法确定、维修反馈闭环，
/// 以及历史共现/条件概率/相似序列/设备关联与 AI 工具接入。
/// </summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class DiagnosisTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 10, 30, 0);
    private static readonly DateTime IncidentStart = new(2026, 12, 23, 10, 23, 1);

    private static readonly (double OffsetSeconds, string AlarmId, string AlarmName)[] StandardSequence =
    [
        (0, "A-PRESS", "气压低报警"),
        (2, "A-FIX", "夹具伸出超时"),
        (4, "A-POS", "工件未到位"),
        (7, "A-ROBOT", "机器人等待超时"),
        (14, "A-STOP", "自动循环停止"),
    ];

    // ──────────── 验收：连续报警归组 / 首发报警 / 时间轴 ────────────

    [Fact]
    public void Incidents_GroupConsecutiveAlarms_AndSplitByGap()
    {
        using var fixture = new Fixture();
        fixture.AddStandardIncident(IncidentStart);
        fixture.AddAlarm(IncidentStart.AddMinutes(17), "A-MAT", "缺料报警");

        var incidents = fixture.Analyzer.BuildIncidents(
            fixture.Device.Id,
            fixture.Device.Name,
            IncidentStart.AddHours(-1),
            Now.AddHours(1));

        Assert.Equal(2, incidents.Count);
        var first = incidents[0];
        Assert.Equal("INC-dev-robot-20261223102301", first.Id);
        Assert.Equal(5, first.AlarmCount);
        Assert.Equal("A-PRESS>A-FIX>A-POS>A-ROBOT>A-STOP", first.Signature);
        Assert.Equal("气压低报警", first.FirstOutAlarmName);
        Assert.Equal(IncidentStart, first.StartTime);
        Assert.Equal(IncidentStart.AddSeconds(14), first.EndTime);
        Assert.Single(incidents[1].Alarms);
        Assert.Equal("缺料报警", incidents[1].FirstOutAlarmName);
    }

    [Fact]
    public void FirstOut_IsEarliestAlarm_AndOffsetsAreComputed()
    {
        using var fixture = new Fixture();
        fixture.AddStandardIncident(IncidentStart);
        var incident = fixture.Analyzer
            .BuildIncidents(fixture.Device.Id, fixture.Device.Name, IncidentStart.AddHours(-1), Now)
            .Single();

        var firstOut = FirstOutAlarmAnalyzer.Analyze(incident);

        Assert.NotNull(firstOut);
        Assert.Equal("A-PRESS", firstOut!.AlarmId);
        Assert.Equal("气压低报警", firstOut.AlarmName);
        Assert.Equal(IncidentStart, firstOut.Time);
        Assert.Equal(4, firstOut.SubsequentCount);
        Assert.Equal(2, firstOut.Subsequent[0].OffsetSeconds);
        Assert.Equal("夹具伸出超时", firstOut.Subsequent[0].AlarmName);
        Assert.Equal(14, firstOut.Subsequent[^1].OffsetSeconds);
        Assert.Equal("A-PRESS", FirstOutAlarmAnalyzer.FindFirstOutAlarmId(incident));
    }

    [Fact]
    public void Report_Timeline_IsChronological_AndShowsStatusAndRecovery()
    {
        using var fixture = new Fixture();
        fixture.AddStandardIncident(IncidentStart);

        var report = fixture.Analyzer.AnalyzeRange(IncidentStart.AddHours(-1), Now, Now, fixture.Device.Id);

        Assert.Equal(DiagnosisConclusion.Determined, report.Conclusion);
        var timeline = report.Timeline;
        Assert.True(timeline.Count >= 8, $"时间轴条目过少：{timeline.Count}");
        for (var i = 1; i < timeline.Count; i++)
            Assert.True(timeline[i].Time >= timeline[i - 1].Time, "时间轴未按时间升序排列");

        var first = Assert.Single(timeline, item => item.Kind == DiagnosisTimelineKind.Alarm && item.IsFirstOut);
        Assert.Equal("气压低报警", first.Label);
        Assert.Equal(IncidentStart, first.Time);
        Assert.Contains(timeline, item => item.Kind == DiagnosisTimelineKind.Recovery && item.Label == "气压低报警");
        Assert.Contains(timeline, item => item.Kind == DiagnosisTimelineKind.StatusChange);

        var text = AssistantDiagnosisVocabulary.FormatReport(report);
        Assert.Contains("事件时间轴", text);
        Assert.Contains("首发报警", text);
        Assert.Contains("10:23:01 报警 气压低报警（首发）", text);
        Assert.Contains("10:23:03 报警 夹具伸出超时（+2秒）", text);
    }

    // ──────────── 验收：每个候选原因必须有证据 / 区分已确认与推测 ────────────

    [Fact]
    public void Candidates_EveryCauseHasEvidence_AndStatisticsAreSuspected()
    {
        using var fixture = new Fixture();
        for (var offset = 1; offset <= 3; offset++)
            fixture.AddStandardIncident(IncidentStart.AddDays(-offset));
        fixture.AddStandardIncident(IncidentStart);

        var report = fixture.Analyzer.AnalyzeRange(IncidentStart.AddHours(-1), Now, Now, fixture.Device.Id);

        Assert.Equal(DiagnosisConclusion.Determined, report.Conclusion);
        Assert.NotEmpty(report.Candidates);
        Assert.False(report.HasConfirmedCause);
        Assert.All(report.Candidates, candidate =>
        {
            Assert.True(candidate.Evidence.Count >= 2, $"{candidate.Name} 证据不足");
            Assert.All(candidate.Evidence, evidence => Assert.False(string.IsNullOrWhiteSpace(evidence.Description)));
            Assert.NotEqual(CauseStatus.Confirmed, candidate.Status);
            Assert.NotEmpty(candidate.RecommendedChecks);
        });

        var primary = report.PrimaryCandidate!;
        Assert.Equal(CauseStatus.HighlyCorrelated, primary.Status);
        Assert.Equal(DiagnosisLevel.HighlyCorrelated, report.Level);
        Assert.Equal(AssistantDiagnosisVocabulary.CausePressureLow, primary.Name);
        Assert.Contains(primary.Evidence, evidence => evidence.Kind == DiagnosisEvidenceKind.FirstOut);
        Assert.Contains(primary.Evidence, evidence => evidence.Kind == DiagnosisEvidenceKind.TimeOrder);
        Assert.Contains(primary.Evidence, evidence => evidence.Kind == DiagnosisEvidenceKind.ConditionalProbability);
        Assert.Contains(primary.Evidence, evidence => evidence.Kind == DiagnosisEvidenceKind.CoOccurrence);
        Assert.Contains(primary.Evidence, evidence => evidence.Kind == DiagnosisEvidenceKind.Sequence);
        Assert.True(primary.Confidence > 0.5, $"置信度过低：{primary.Confidence}");
        Assert.Contains("气源", primary.RecommendedChecks[0]);

        // 后续的夹具报警有历史条件概率与相似序列支持，可作为次要候选
        Assert.Contains(report.Candidates, candidate => candidate.Name == AssistantDiagnosisVocabulary.CauseFixture);

        var text = AssistantDiagnosisVocabulary.FormatReport(report);
        Assert.Contains("推测原因", text);
        Assert.Contains("当前证据支持优先排查", text);
        Assert.Contains("建议排查", text);
        Assert.Contains("证据：", text);
    }

    [Fact]
    public void Correlation_ComputesConditionalProbabilityAndLift()
    {
        var history = new InMemoryHistoryService();
        var builder = new AlarmIncidentBuilder(history, history);
        var start = new DateTime(2026, 12, 20, 9, 0, 0);
        for (var i = 0; i < 3; i++)
            AddSequence(history, start.AddDays(i), ("A", "气压低报警"), ("B", "夹具伸出超时"));
        AddSequence(history, start.AddDays(3), ("A", "气压低报警"), ("C", "工件未到位"));
        AddSequence(history, start.AddDays(4), ("C", "工件未到位"));

        var incidents = builder.Build("dev", "设备03", start.AddDays(-1), start.AddDays(6));
        var correlations = new AlarmCorrelationEngine().Analyze(incidents);

        var pair = AlarmCorrelationEngine.Find(correlations, "A", "气压低报警", "B", "夹具伸出超时");
        Assert.NotNull(pair);
        Assert.Equal(4, pair!.TotalA);
        Assert.Equal(3, pair.TotalB);
        Assert.Equal(3, pair.TogetherCount);
        Assert.Equal(0.75, pair.ConditionalProbability, 3);
        Assert.True(pair.Lift > 1.0, $"提升度应大于 1：{pair.Lift}");
        Assert.True(pair.IsSignificant(2, 0.5));

        // 方向性：P(B|A) 存在，P(A|B) 不一定相同
        var reverse = AlarmCorrelationEngine.Find(correlations, "B", "夹具伸出超时", "A", "气压低报警");
        Assert.NotNull(reverse);
        Assert.Equal(1.0, reverse!.ConditionalProbability, 3);
    }

    [Fact]
    public void SequenceMatcher_UsesLcsSimilarity()
    {
        var target = MakeIncident("t", IncidentStart,
            ("A", "气压低报警"), ("B", "夹具伸出超时"), ("C", "工件未到位"), ("D", "机器人等待超时"));
        var similar = MakeIncident("h1", IncidentStart.AddDays(-1),
            ("A", "气压低报警"), ("B", "夹具伸出超时"), ("C", "工件未到位"));
        var different = MakeIncident("h2", IncidentStart.AddDays(-2),
            ("X", "缺料报警"), ("Y", "温度过高"));

        var matcher = new AlarmSequenceMatcher();

        Assert.Equal(0.75, matcher.Similarity(target, similar), 3);
        Assert.Equal(0, matcher.Similarity(target, different), 3);

        var match = Assert.Single(matcher.FindSimilar(target, [similar, different], 0.6));
        Assert.Equal("h1", match.Historical.Id);
        Assert.Equal(["A", "B", "C"], match.MatchedAlarmIds);
    }

    [Fact]
    public void Topology_OtherDeviceEarlierAlarm_IsEvidence()
    {
        using var fixture = new Fixture();
        fixture.AddStandardIncident(IncidentStart);
        fixture.AddAlarm(
            IncidentStart.AddSeconds(-3),
            "P-OVERLOAD",
            "冲压机过载",
            deviceId: fixture.OtherDevice.Id,
            deviceName: fixture.OtherDevice.Name);

        var report = fixture.Analyzer.AnalyzeRange(IncidentStart.AddHours(-1), Now, Now, fixture.Device.Id);

        var primary = report.PrimaryCandidate!;
        Assert.Contains(primary.Evidence, evidence =>
            evidence.Kind == DiagnosisEvidenceKind.Topology
            && evidence.Description.Contains("冲压机1")
            && evidence.Description.Contains("冲压机过载"));
    }

    // ──────────── 验收：证据不足时返回无法确定 ────────────

    [Fact]
    public void InsufficientEvidence_ReturnsUnableToDetermine()
    {
        using var fixture = new Fixture();
        fixture.AddAlarm(IncidentStart, "A-TEMP", "温度过高报警");

        var report = fixture.Analyzer.AnalyzeRange(IncidentStart.AddHours(-1), Now, Now, fixture.Device.Id);

        Assert.Equal(DiagnosisConclusion.Insufficient, report.Conclusion);
        Assert.Empty(report.Candidates);
        Assert.False(report.IsSufficient);
        Assert.Contains("无法确定", report.ConclusionText);
        Assert.Contains("无法确定", AssistantDiagnosisVocabulary.FormatReport(report));

        var empty = fixture.Analyzer.AnalyzeRange(Now.AddDays(-5), Now.AddDays(-4), Now, fixture.Device.Id);
        Assert.Equal(DiagnosisConclusion.NoIncident, empty.Conclusion);
        Assert.Contains("没有报警事件", AssistantDiagnosisVocabulary.FormatReport(empty));
    }

    // ──────────── 验收：支持维修人员反馈真实故障原因 ────────────

    [Fact]
    public void Feedback_ConfirmsCause_AndIsPersistedForLaterAnalysis()
    {
        using var fixture = new Fixture();
        for (var offset = 1; offset <= 3; offset++)
            fixture.AddStandardIncident(IncidentStart.AddDays(-offset));
        fixture.AddStandardIncident(IncidentStart);

        var before = fixture.Analyzer.AnalyzeRange(IncidentStart.AddHours(-1), Now, Now, fixture.Device.Id);
        Assert.False(before.HasConfirmedCause);
        Assert.NotEqual(CauseStatus.Confirmed, before.PrimaryCandidate!.Status);
        Assert.Equal(DiagnosisLevel.HighlyCorrelated, before.Level);

        var target = fixture.Analyzer.ResolveFeedbackTarget(fixture.Device.Id, before.IncidentId, Now);
        Assert.Equal("INC-dev-robot-20261223102301", target.IncidentId);
        Assert.Equal("A-PRESS>A-FIX>A-POS>A-ROBOT>A-STOP", target.Signature);
        Assert.Equal("A-PRESS", target.FirstOutAlarmId);
        Assert.Equal("气压低报警", target.FirstOutAlarmName);

        var saved = fixture.Feedback.Add(new DiagnosisFeedbackRecord
        {
            DeviceId = fixture.Device.Id,
            DeviceName = fixture.Device.Name,
            IncidentId = target.IncidentId,
            Signature = target.Signature,
            FirstOutAlarmId = target.FirstOutAlarmId,
            FirstOutAlarmName = target.FirstOutAlarmName,
            ConfirmedCause = "减压阀故障导致供气压力不足",
            Notes = "更换减压阀后恢复",
            ReportedBy = "维修工张三",
            ReportedAt = Now.AddMinutes(5),
        }, Now.AddMinutes(5));
        Assert.StartsWith("DF-20261223-", saved.Id);

        // 反馈已落盘：新实例可读回
        var reloaded = new DiagnosisFeedbackStore(fixture.Settings);
        var persisted = Assert.Single(reloaded.Snapshot());
        Assert.Equal("减压阀故障导致供气压力不足", persisted.ConfirmedCause);
        Assert.Equal("A-PRESS>A-FIX>A-POS>A-ROBOT>A-STOP", persisted.Signature);

        var after = fixture.Analyzer.AnalyzeRange(IncidentStart.AddHours(-1), Now.AddMinutes(10), Now.AddMinutes(10), fixture.Device.Id);
        Assert.Equal(DiagnosisConclusion.Determined, after.Conclusion);
        Assert.True(after.HasConfirmedCause);
        var primary = after.PrimaryCandidate!;
        Assert.Equal(CauseStatus.Confirmed, primary.Status);
        Assert.Equal(1.0, primary.Confidence);
        Assert.Equal("feedback", primary.Source);
        Assert.Equal("减压阀故障导致供气压力不足", primary.Name);
        Assert.Contains(primary.Evidence, evidence =>
            evidence.Kind == DiagnosisEvidenceKind.Feedback
            && evidence.Description.Contains("维修工张三")
            && evidence.Description.Contains("减压阀故障导致供气压力不足"));
        Assert.Contains("已确认原因", AssistantDiagnosisVocabulary.FormatReport(after));
        Assert.Contains("维修反馈已确认", after.ConclusionText);
    }

    [Fact]
    public void RelatedFeedback_SameFirstOut_IsEvidenceButNotConfirmed()
    {
        using var fixture = new Fixture();
        fixture.AddStandardIncident(IncidentStart);

        var otherStart = IncidentStart.AddDays(-1);
        fixture.AddAlarm(otherStart, "A-PRESS", "气压低报警");
        fixture.AddAlarm(otherStart.AddSeconds(2), "A-LEAK", "气路泄漏");
        var otherIncident = fixture.Analyzer
            .BuildIncidents(fixture.Device.Id, fixture.Device.Name, otherStart.AddHours(-1), otherStart.AddHours(1))
            .Single();
        fixture.Feedback.Add(new DiagnosisFeedbackRecord
        {
            DeviceId = fixture.Device.Id,
            DeviceName = fixture.Device.Name,
            IncidentId = otherIncident.Id,
            Signature = otherIncident.Signature,
            FirstOutAlarmId = otherIncident.FirstOutAlarmId,
            FirstOutAlarmName = otherIncident.FirstOutAlarmName,
            ConfirmedCause = "减压阀泄漏",
            ReportedBy = "维修工李四",
            ReportedAt = Now.AddMinutes(-30),
        }, Now.AddMinutes(-30));

        var report = fixture.Analyzer.AnalyzeRange(IncidentStart.AddHours(-1), Now, Now, fixture.Device.Id);

        Assert.False(report.HasConfirmedCause);
        var primary = report.PrimaryCandidate!;
        Assert.Equal(CauseStatus.Suspected, primary.Status);
        Assert.Contains(primary.Evidence, evidence =>
            evidence.Kind == DiagnosisEvidenceKind.Feedback
            && evidence.Description.Contains("历史反馈")
            && evidence.Description.Contains("减压阀泄漏"));
    }

    [Fact]
    public void FeedbackTool_RecordsThroughActionService_AndDrivesSubsequentDiagnosis()
    {
        using var fixture = new Fixture();
        for (var offset = 1; offset <= 3; offset++)
            fixture.AddStandardIncident(IncidentStart.AddDays(-offset));
        fixture.AddStandardIncident(IncidentStart);

        var report = fixture.Analyzer.AnalyzeRange(IncidentStart.AddHours(-1), Now, Now, fixture.Device.Id);
        var store = new AssistantActionStore(fixture.Settings);
        var audit = new AssistantActionAuditService();
        var approvals = new AssistantActionApprovalService(null, audit);
        var actions = new AssistantActionService(store, approvals, audit, fixture.Devices, fixture.Analyzer, fixture.Feedback);

        Assert.Equal(AssistantActionLevel.L1, AssistantActionPolicy.Classify(AssistantActionPolicy.ToolSubmitDiagnosisFeedback));

        // 缺少原因时给出明确校验提示
        var missing = actions.Execute(
            AssistantActionPolicy.ToolSubmitDiagnosisFeedback,
            JsonSerializer.Serialize(new { device = fixture.Device.Name }),
            Now,
            null,
            UserRole.Operator,
            CancellationToken.None);
        Assert.Equal(AssistantActionOutcome.Invalid, missing.Outcome);
        Assert.Equal(AssistantDiagnosisVocabulary.FeedbackCauseRequired, missing.Message);

        // 事件编号不存在时拒绝写入
        var unknown = actions.Execute(
            AssistantActionPolicy.ToolSubmitDiagnosisFeedback,
            JsonSerializer.Serialize(new { device = fixture.Device.Name, incident_id = "INC-unknown", cause = "减压阀故障" }),
            Now,
            null,
            UserRole.Operator,
            CancellationToken.None);
        Assert.Equal(AssistantActionOutcome.Invalid, unknown.Outcome);
        Assert.Equal(AssistantDiagnosisVocabulary.FeedbackTargetMissing, unknown.Message);

        var args = JsonSerializer.Serialize(new
        {
            device = fixture.Device.Name,
            incident_id = report.IncidentId,
            cause = "减压阀故障",
            notes = "更换减压阀后恢复",
        });
        var executed = actions.Execute(
            AssistantActionPolicy.ToolSubmitDiagnosisFeedback,
            args,
            Now,
            null,
            UserRole.Operator,
            CancellationToken.None);

        Assert.Equal(AssistantActionOutcome.Executed, executed.Outcome);
        Assert.StartsWith("DF-20261223-", executed.RecordId);
        Assert.Contains("减压阀故障", executed.Message);
        var record = Assert.Single(fixture.Feedback.Snapshot());
        Assert.Equal(fixture.Device.Id, record.DeviceId);
        Assert.Equal("A-PRESS", record.FirstOutAlarmId);
        Assert.Equal("A-PRESS>A-FIX>A-POS>A-ROBOT>A-STOP", record.Signature);
        Assert.Equal("Operator", record.ReportedBy);
        Assert.Equal("更换减压阀后恢复", record.Notes);

        // 幂等：相同反馈不重复保存
        var duplicate = actions.Execute(
            AssistantActionPolicy.ToolSubmitDiagnosisFeedback,
            args,
            Now.AddMinutes(1),
            null,
            UserRole.Operator,
            CancellationToken.None);
        Assert.Equal(AssistantActionOutcome.Duplicate, duplicate.Outcome);
        Assert.Single(fixture.Feedback.Snapshot());

        // 后续分析引用已确认原因
        var after = fixture.Analyzer.AnalyzeRange(IncidentStart.AddHours(-1), Now, Now, fixture.Device.Id);
        Assert.True(after.HasConfirmedCause);
        Assert.Equal("减压阀故障", after.PrimaryCandidate!.Name);
        Assert.Equal(CauseStatus.Confirmed, after.PrimaryCandidate.Status);
    }

    // ──────────── AI 工具接入 ────────────

    [Fact]
    public void Broker_DiagnosisTool_ReturnsTimelineAndEvidence()
    {
        using var fixture = new Fixture();
        for (var offset = 1; offset <= 3; offset++)
            fixture.AddStandardIncident(IncidentStart.AddDays(-offset));
        fixture.AddStandardIncident(IncidentStart);

        Assert.Contains(
            AssistantToolCatalog.ForRole(UserRole.Operator),
            tool => tool.Name == "query_alarm_diagnosis");
        Assert.Contains(
            AssistantToolCatalog.ForRole(UserRole.Operator),
            tool => tool.Name == AssistantActionPolicy.ToolSubmitDiagnosisFeedback);
        Assert.Equal(AssistantActionLevel.L0, AssistantActionPolicy.Classify("query_alarm_diagnosis"));

        var broker = new AssistantToolBroker(
            null!,
            null!,
            new RoleAuth(UserRole.Operator),
            null,
            null,
            null,
            null,
            null,
            fixture.Analyzer);

        var text = broker.Execute(
            "query_alarm_diagnosis",
            "{}",
            Now,
            null,
            "分析一下刚才为什么报警",
            CancellationToken.None);

        Assert.Contains("首发报警", text);
        Assert.Contains("气压低报警", text);
        Assert.Contains("事件时间轴", text);
        Assert.Contains("10:23:01 报警 气压低报警（首发）", text);
        Assert.Contains("候选原因", text);
        Assert.Contains("推测原因", text);
        Assert.Contains("证据：", text);
        Assert.Contains("当前证据支持优先排查", text);
    }

    [Fact]
    public void SameSignatureSecondIncident_IsNotAutoConfirmed_AndHistoricalFeedbackOnlyBoostsRanking()
    {
        using var fixture = new Fixture();
        var firstTime = IncidentStart.AddDays(-1);
        fixture.AddStandardIncident(firstTime);
        var firstIncident = fixture.Analyzer
            .BuildIncidents(fixture.Device.Id, fixture.Device.Name, firstTime.AddHours(-1), firstTime.AddHours(1))
            .Single();

        // 第一次故障人工确认：减压阀损坏
        fixture.Feedback.Add(new DiagnosisFeedbackRecord
        {
            DeviceId = fixture.Device.Id,
            DeviceName = fixture.Device.Name,
            IncidentId = firstIncident.Id,
            Signature = firstIncident.Signature,
            FirstOutAlarmId = firstIncident.FirstOutAlarmId,
            FirstOutAlarmName = firstIncident.FirstOutAlarmName,
            ConfirmedCause = "减压阀损坏",
            ReportedBy = "维修工张三",
            ReportedAt = firstTime.AddMinutes(10),
        }, firstTime.AddMinutes(10));

        // 第二次故障：报警序列完全相同，但尚未人工确认（实际可能是气压传感器异常）
        fixture.AddStandardIncident(IncidentStart);
        var report = fixture.Analyzer.AnalyzeRange(IncidentStart.AddHours(-1), Now, Now, fixture.Device.Id);

        Assert.Equal(DiagnosisConclusion.Determined, report.Conclusion);
        Assert.False(report.HasConfirmedCause);
        Assert.NotEqual(DiagnosisLevel.Confirmed, report.Level);
        Assert.All(report.Candidates, c =>
        {
            Assert.NotEqual(CauseStatus.Confirmed, c.Status);
            Assert.True(c.Confidence < 1.0, $"未确认候选置信度不应达到 100%：{c.Confidence}");
        });
        Assert.Contains(report.Candidates, c => c.Name == "减压阀损坏" && c.Status != CauseStatus.Confirmed);
    }

    [Fact]
    public void DiagnosisLevel_CoversAllFourLevels()
    {
        using var fixture = new Fixture();
        // 1. 数据不足：单条无明显规律的报警
        var t1 = IncidentStart.AddDays(-5);
        fixture.AddAlarm(t1, "A-UNK", "未知信号报警");
        var insufficient = fixture.Analyzer.AnalyzeRange(t1.AddMinutes(-5), t1.AddMinutes(5), Now, fixture.Device.Id);
        Assert.Equal(DiagnosisConclusion.Insufficient, insufficient.Conclusion);
        Assert.Equal(DiagnosisLevel.InsufficientData, insufficient.Level);

        // 2. 疑似原因：仅有规则和报警时序支持（无多维统计证据）
        var t2 = IncidentStart.AddDays(-3);
        fixture.AddAlarm(t2, "A-TEMP", "温度过高报警");
        fixture.AddAlarm(t2.AddSeconds(3), "A-STOP", "自动循环停止");
        var suspected = fixture.Analyzer.AnalyzeRange(t2.AddMinutes(-5), t2.AddMinutes(5), Now, fixture.Device.Id);
        Assert.Equal(DiagnosisConclusion.Determined, suspected.Conclusion);
        Assert.Equal(DiagnosisLevel.Suspected, suspected.Level);

        // 3. 高度相关：多项独立证据支持
        for (var offset = 1; offset <= 2; offset++)
            fixture.AddStandardIncident(IncidentStart.AddDays(-offset));
        fixture.AddStandardIncident(IncidentStart);
        var correlated = fixture.Analyzer.AnalyzeRange(IncidentStart.AddHours(-1), Now, Now, fixture.Device.Id);
        Assert.Equal(DiagnosisLevel.HighlyCorrelated, correlated.Level);

        // 4. 已确认：本次故障经过人工确认
        var target = fixture.Analyzer.ResolveFeedbackTarget(fixture.Device.Id, correlated.IncidentId, Now);
        fixture.Feedback.Add(new DiagnosisFeedbackRecord
        {
            DeviceId = fixture.Device.Id,
            DeviceName = fixture.Device.Name,
            IncidentId = target.IncidentId,
            Signature = target.Signature,
            FirstOutAlarmId = target.FirstOutAlarmId,
            FirstOutAlarmName = target.FirstOutAlarmName,
            ConfirmedCause = "气压传感器异常",
            ReportedBy = "维修工李四",
            ReportedAt = Now.AddMinutes(1),
        }, Now.AddMinutes(1));
        var confirmed = fixture.Analyzer.AnalyzeRange(IncidentStart.AddHours(-1), Now, Now, fixture.Device.Id);
        Assert.Equal(DiagnosisLevel.Confirmed, confirmed.Level);
    }

    [Fact]
    public void Broker_DiagnosisTool_WithNoAlarm_ReportsNoIncident()
    {
        using var fixture = new Fixture();
        var broker = new AssistantToolBroker(
            null!,
            null!,
            new RoleAuth(UserRole.Operator),
            null,
            null,
            null,
            null,
            null,
            fixture.Analyzer);

        var text = broker.Execute(
            "query_alarm_diagnosis",
            "{}",
            Now,
            null,
            "为什么报警",
            CancellationToken.None);

        Assert.Contains("没有报警事件", text);
    }

    // ──────────── 测试夹具 ────────────

    private static AlarmIncident MakeIncident(
        string id,
        DateTime start,
        params (string Id, string Name)[] alarms)
    {
        var occurrences = alarms
            .Select((alarm, index) => new AlarmOccurrence(alarm.Id, alarm.Name, start.AddSeconds(index * 2), index == 0, index * 2))
            .ToList();
        return new AlarmIncident
        {
            Id = id,
            DeviceId = "dev",
            DeviceName = "设备",
            StartTime = start,
            EndTime = occurrences.Count == 0 ? start : occurrences[^1].Time,
            Alarms = occurrences,
            FirstOutAlarmId = occurrences.Count == 0 ? "" : occurrences[0].AlarmId,
            FirstOutAlarmName = occurrences.Count == 0 ? "" : occurrences[0].AlarmName,
            FirstOutTime = start,
            Signature = string.Join(">", alarms.Select(alarm => alarm.Id)),
        };
    }

    private static void AddSequence(
        InMemoryHistoryService history,
        DateTime start,
        params (string AlarmId, string AlarmName)[] alarms)
    {
        for (var i = 0; i < alarms.Length; i++)
        {
            history.AlarmEvents.Add(new AlarmEventRecord
            {
                DeviceId = "dev",
                DeviceName = "设备03",
                AlarmId = alarms[i].AlarmId,
                AlarmName = alarms[i].AlarmName,
                PlcAddress = "M100",
                EventType = AlarmEventType.Triggered,
                EventTime = start.AddSeconds(i * 2),
                ShiftName = "白班",
            });
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _configDirectory;

        public Fixture()
        {
            _configDirectory = "KanbanDiagnosisTests_" + Guid.NewGuid().ToString("N");
            Settings = new AppSettings { ConfigDirectory = _configDirectory };
            Memory = new InMemoryHistoryService();
            Devices = new DeviceRepository(Settings);
            Device = new Device { Id = "dev-robot", Name = "ABB机器人工作站", MachineType = "RobotCell", TargetCycle = 300 };
            OtherDevice = new Device { Id = "dev-press", Name = "冲压机1", MachineType = "Press", TargetCycle = 300 };
            Devices.Devices.Add(Device);
            Devices.Devices.Add(OtherDevice);
            Feedback = new DiagnosisFeedbackStore(Settings);
            Analyzer = new RootCauseAnalyzer(Memory, Devices, Feedback, Settings);
        }

        public AppSettings Settings { get; }
        public InMemoryHistoryService Memory { get; }
        public DeviceRepository Devices { get; }
        public Device Device { get; }
        public Device OtherDevice { get; }
        public DiagnosisFeedbackStore Feedback { get; }
        public RootCauseAnalyzer Analyzer { get; }

        public void AddStandardIncident(DateTime start)
        {
            foreach (var (offset, id, name) in StandardSequence)
                AddAlarm(start.AddSeconds(offset), id, name);
            AddTransition(start, 1, 2);
            AddAlarm(start.AddSeconds(30), "A-PRESS", "气压低报警", AlarmEventType.Recovered);
            AddTransition(start.AddSeconds(35), 2, 1);
        }

        public AlarmEventRecord AddAlarm(
            DateTime time,
            string alarmId,
            string alarmName,
            AlarmEventType type = AlarmEventType.Triggered,
            string? deviceId = null,
            string? deviceName = null)
        {
            var record = new AlarmEventRecord
            {
                DeviceId = deviceId ?? Device.Id,
                DeviceName = deviceName ?? Device.Name,
                AlarmId = alarmId,
                AlarmName = alarmName,
                PlcAddress = "M100",
                EventType = type,
                EventTime = time,
                ShiftName = "白班",
            };
            Memory.AlarmEvents.Add(record);
            return record;
        }

        public void AddTransition(DateTime time, int fromState, int toState)
        {
            Memory.StatusTransitions.Add(new StatusTransitionRecord
            {
                DeviceId = Device.Id,
                DeviceName = Device.Name,
                PreviousState = fromState,
                CurrentState = toState,
                EventTime = time,
                ShiftName = "白班",
            });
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
}
