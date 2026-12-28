using System.Globalization;
using System.IO;
using System.Text;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Models;
using MainAPP.Resources;
using MainAPP.Services;
using MainAPP.ViewModels;
using OxyPlot;
using OxyPlot.Series;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class AssistantUiTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 10, 0, 0);

    [Fact]
    public void ProgressTracker_MergesSameToolGroup_AndMarksGeneratingActive()
    {
        var tracker = new AssistantProgressTracker();
        tracker.CompleteTool("list_runtime");
        tracker.CompleteTool("list_status");
        tracker.CompleteTool("query_output");
        var active = tracker.BeginGenerating(AssistantUiVocabulary.GeneratingAnswer);

        Assert.Equal(3, tracker.Steps.Count);
        Assert.Equal(AssistantUiVocabulary.ProgressReadDevice, tracker.Steps[0].Text);
        Assert.True(tracker.Steps[0].IsDone);
        Assert.Equal(AssistantUiVocabulary.ProgressQueryProduction, tracker.Steps[1].Text);
        Assert.True(active.IsActive);
        Assert.False(active.IsDone);

        tracker.CompleteGenerating(AssistantUiVocabulary.GeneratedAnswer);
        Assert.True(active.IsDone);
        Assert.False(active.IsActive);
        Assert.Equal(AssistantUiVocabulary.GeneratedAnswer, active.Text);

        tracker.CompleteTool("list_alarms");
        Assert.Equal(3, tracker.Steps.Count); // 新工具查询使旧的“正在生成”失效
        Assert.Equal(AssistantUiVocabulary.ProgressQueryAlarms, tracker.Steps[2].Text);
    }

    [Fact]
    public void AnswerActionPlanner_PlansButtonsByContent()
    {
        var simple = AssistantAnswerActionPlanner.Plan(["query_output"], "今天产量 100", evidenceCount: 1);
        Assert.Contains(AssistantAnswerActionKind.ViewRawData, simple);
        Assert.Contains(AssistantAnswerActionKind.ViewTrendChart, simple);
        Assert.Contains(AssistantAnswerActionKind.OpenDeviceDetail, simple);
        Assert.Contains(AssistantAnswerActionKind.MarkCorrect, simple);
        Assert.Contains(AssistantAnswerActionKind.MarkWrong, simple);
        Assert.DoesNotContain(AssistantAnswerActionKind.OpenAlarmCenter, simple);

        var alarms = AssistantAnswerActionPlanner.Plan(["list_alarms"], "设备03发生夹具报警", evidenceCount: 1);
        Assert.Contains(AssistantAnswerActionKind.OpenAlarmCenter, alarms);
        Assert.Contains(AssistantAnswerActionKind.ExportReport, alarms);
        Assert.Contains(AssistantAnswerActionKind.CreateFollowUpTask, alarms);

        var memoryOnly = AssistantAnswerActionPlanner.Plan(["save_memory"], "已记住", evidenceCount: 0);
        Assert.Equal(
            [AssistantAnswerActionKind.MarkCorrect, AssistantAnswerActionKind.MarkWrong],
            memoryOnly);
    }

    [Fact]
    public void RawDataFormatter_IncludesQueryTimeAndToolStatus()
    {
        var records = new List<AssistantToolRecord>
        {
            new("query_output", "产量", "{\"period\":\"今天\"}", "产量：100", "ok"),
            new("list_alarms", "报警", "{}", "没有权限", "denied"),
        };

        var text = AssistantRawDataFormatter.Format(records, Now);
        Assert.Contains("2026-12-23 10:00:00", text, StringComparison.Ordinal);
        Assert.Contains("[1] 产量（成功）", text, StringComparison.Ordinal);
        Assert.Contains("参数：{\"period\":\"今天\"}", text, StringComparison.Ordinal);
        Assert.Contains("结果：产量：100", text, StringComparison.Ordinal);
        Assert.Contains("[2] 报警（无权限）", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TrendBuilder_BuildsTimeSeriesFromEvidence()
    {
        var evidence = new List<AssistantEvidence>
        {
            new("E1", "D1", AssistantMetric.Output, 100m, "件", Now.AddHours(-2), Now.AddHours(-1), "snap", Now),
            new("E2", "D1", AssistantMetric.Output, 120m, "件", Now.AddHours(-1), Now, "snap", Now),
        };
        var model = AssistantTrendBuilder.Build(evidence);
        Assert.NotNull(model);
        Assert.Single(model!.Series);
        Assert.Equal(2, ((LineSeries)model.Series[0]).Points.Count);
    }

    [Fact]
    public void FeedbackStore_SavesAndDeduplicatesByFingerprint()
    {
        var path = Path.Combine(Path.GetTempPath(), "kanban-assistant-ui-fb-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new AssistantFeedbackStore(path);
            var first = store.Save("为什么停机？", "夹具报警导致", false, "设备03", Now);
            Assert.Equal(AssistantFeedbackStore.VerdictWrong, first.Verdict);
            Assert.Equal("设备03", first.DeviceName);

            var updated = store.Save("为什么停机？", "夹具报警导致", true, "设备03", Now.AddMinutes(1));
            Assert.Equal(first.Id, updated.Id);
            Assert.Equal(AssistantFeedbackStore.VerdictCorrect, updated.Verdict);
            Assert.Single(store.Snapshot());

            var reopened = new AssistantFeedbackStore(path);
            Assert.Single(reopened.Snapshot());
            Assert.Equal(AssistantFeedbackStore.VerdictCorrect, reopened.Snapshot()[0].Verdict);

            File.WriteAllText(path, "{broken json");
            Assert.Empty(new AssistantFeedbackStore(path).Snapshot());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void AnswerFingerprint_IsStableAndDistinguishesAnswers()
    {
        Assert.Equal(AssistantAnswerFingerprint.Of("Q", "A"), AssistantAnswerFingerprint.Of(" Q ", " A "));
        Assert.NotEqual(AssistantAnswerFingerprint.Of("Q", "A"), AssistantAnswerFingerprint.Of("Q", "B"));
    }

    [Fact]
    public void ReportService_GeneratesDailyWeeklyHandover_WithTimestampAndValidity()
    {
        var query = new StubQueryEngine("产量：320 件");
        var facts = new StubFactSheet("明细数据");
        var service = new AssistantReportService(facts, query, clock: () => Now);

        foreach (var kind in new[] { AssistantReportKind.Daily, AssistantReportKind.Weekly, AssistantReportKind.Handover })
        {
            var report = service.Generate(kind, Now, "设备03");
            Assert.Contains(AssistantUiVocabulary.ReportHeaderGeneratedAt.Replace("{0:yyyy-MM-dd HH:mm:ss}", "2026-12-23 10:00:00"), report.Content, StringComparison.Ordinal);
            Assert.Contains("设备范围：设备03", report.Content, StringComparison.Ordinal);
            Assert.Contains(AssistantUiVocabulary.ReportSectionOutput, report.Content, StringComparison.Ordinal);
            Assert.Contains(AssistantUiVocabulary.ReportSectionOee, report.Content, StringComparison.Ordinal);
            Assert.Contains(AssistantUiVocabulary.ReportFooter, report.Content, StringComparison.Ordinal);
        }

        var dir = Path.Combine(Path.GetTempPath(), "kanban-assistant-ui-reports-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = AssistantReportExporter.ExportReport(service.Generate(AssistantReportKind.Daily, Now), dir);
            Assert.True(File.Exists(path));
            Assert.Contains("日报", File.ReadAllText(path, Encoding.UTF8), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void DiscoveryBuilder_MapsSeveritiesDurationsAndEvidence()
    {
        var events = new[]
        {
            new AnomalyEvent
            {
                Id = "A1",
                Rule = AnomalyRuleKind.LongDowntime,
                DeviceId = "D3",
                DeviceName = "设备03",
                Severity = AnomalySeverity.Critical,
                DetectedAt = Now,
                WindowStart = Now.AddMinutes(-23),
                WindowEnd = Now,
                Summary = "连续停机 23 分钟",
                Metrics = [new AnomalyMetric("停机时长", 23, 5, "分钟")],
                Evidence = ["停机记录 3 条"],
                ActionQuestion = "请分析设备03连续停机原因",
            },
            new AnomalyEvent
            {
                Id = "A2",
                Rule = AnomalyRuleKind.CycleTimeIncrease,
                DeviceId = "D5",
                DeviceName = "设备05",
                Severity = AnomalySeverity.Medium,
                DetectedAt = Now,
                WindowStart = Now.AddMinutes(-42),
                WindowEnd = Now,
                Summary = "节拍增加 18%",
            },
        };

        var cards = AssistantDiscoveryBuilder.Build(events, now: Now);
        Assert.Equal(2, cards.Count);
        Assert.Equal(AssistantDiscoverySeverity.High, cards[0].Severity);
        Assert.Equal("设备03", cards[0].DeviceName);
        Assert.Equal("23 分钟", cards[0].DurationText);
        Assert.Equal(AssistantUiVocabulary.SeverityHigh, cards[0].SeverityText);
        Assert.Contains(cards[0].Evidence,
            item => item.Contains("停机时长：23分钟（基线 5分钟）", StringComparison.Ordinal));
        Assert.Equal("42 分钟", cards[1].DurationText);
    }

    [Fact]
    public void DiscoveryViewModel_RefreshExpandAnalyzeAndIgnore()
    {
        var events = new[]
        {
            new AnomalyEvent
            {
                Id = "A1",
                Rule = AnomalyRuleKind.AlarmFrequency,
                DeviceId = "D3",
                DeviceName = "设备03",
                Severity = AnomalySeverity.High,
                DetectedAt = Now,
                WindowStart = Now.AddMinutes(-30),
                WindowEnd = Now,
                Summary = "重复报警",
                ActionQuestion = "请分析设备03重复报警原因",
            },
        };
        var ignored = new List<AnomalyEvent>();
        string? asked = null;
        var vm = new AssistantDiscoveryViewModel(
            clock: () => Now,
            eventsProvider: () => events,
            ignoreHandler: ignored.Add)
        {
            AskHandler = question => { asked = question; return Task.CompletedTask; },
        };

        Assert.Single(vm.Cards);
        var card = vm.Cards[0];
        Assert.False(card.IsExpanded);
        vm.ToggleExpandCommand.Execute(card);
        Assert.True(card.IsExpanded);

        vm.AnalyzeCommand.Execute(card);
        Assert.Equal(AssistantDiscoveryStatus.Analyzed, card.Status);
        Assert.Equal("请分析设备03重复报警原因", asked);

        vm.IgnoreCommand.Execute(card);
        Assert.Equal(AssistantDiscoveryStatus.Ignored, card.Status);
        Assert.Single(ignored);
    }

    [Fact]
    public async Task DiagnosisViewModel_RunsAndExportsReport()
    {
        var report = new DiagnosisReport
        {
            ConclusionText = "疑似夹具传感器松动",
            Summary = "首发报警为夹具未夹紧",
            DeviceName = "设备03",
            GeneratedAt = Now,
            Candidates = [],
        };
        var dir = Path.Combine(Path.GetTempPath(), "kanban-assistant-ui-diag-" + Guid.NewGuid().ToString("N"));
        try
        {
            var vm = new AssistantDiagnosisViewModel(
                clock: () => Now,
                analyzeOverride: (_, _, _) => report,
                exportDirectory: dir);
            await vm.RunCommand.ExecuteAsync(null);

            Assert.True(vm.HasReport);
            Assert.Contains("夹具传感器松动", vm.ConclusionText, StringComparison.Ordinal);
            vm.ExportCommand.Execute(null);
            Assert.Contains("已导出诊断报告", vm.StatusText, StringComparison.Ordinal);
            Assert.Single(Directory.EnumerateFiles(dir, "*.md"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task ReportViewModel_GeneratesAndExports()
    {
        var service = new AssistantReportService(new StubFactSheet("明细"), new StubQueryEngine("产量：200 件"), clock: () => Now);
        var dir = Path.Combine(Path.GetTempPath(), "kanban-assistant-ui-repvm-" + Guid.NewGuid().ToString("N"));
        try
        {
            var vm = new AssistantReportViewModel(service, clock: () => Now, exportDirectory: dir);
            await vm.GenerateCommand.ExecuteAsync(null);
            Assert.True(vm.HasReport);
            Assert.Contains("生产日报", vm.Title, StringComparison.Ordinal);
            vm.ExportCommand.Execute(null);
            Assert.True(vm.HasSavedReports);
            Assert.Single(vm.SavedReports);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void KnowledgeViewModel_WithNullService_ShowsEmptyWithoutCrashing()
    {
        var vm = new AssistantKnowledgeViewModel();
        Assert.True(vm.IsEmpty);
        Assert.Empty(vm.Hits);
        Assert.Equal("共 0 份资料", vm.DocCountText);
    }

    [Fact]
    public async Task AssistantViewModel_ShowsProgressAndAnswerActions_AndRecordsFeedback()
    {
        var chat = new TextOnlyChat("今天产量 120 件。");
        var feedbackDir = Path.Combine(Path.GetTempPath(), "kanban-assistant-ui-fbvm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(feedbackDir);
        var feedback = new AssistantFeedbackStore(Path.Combine(feedbackDir, AssistantFeedbackStore.FileName));
        var context = new AssistantContextStore(() => "设备03");
        try
        {
            var engine = new StubQueryEngine("今天产量 120 件。");
            var vm = new AssistantViewModel(chat, context, localQuery: engine, feedback: feedback, clock: () => Now,
                exportDirectory: feedbackDir);
            Assert.Equal(0, vm.SelectedTabIndex);
            Assert.NotNull(vm.Discovery);
            Assert.NotNull(vm.Diagnosis);
            Assert.NotNull(vm.Reports);
            Assert.NotNull(vm.Knowledge);
            await vm.AskQuestionAsync("今天产量多少");

            var answer = Assert.Single(vm.Messages.Where(turn => !turn.IsUser));
            Assert.Contains("今天产量", answer.Text, StringComparison.Ordinal);
            Assert.True(vm.ProgressSteps.Any(step => step.Text.Contains(AssistantUiVocabulary.GeneratedAnswer, StringComparison.Ordinal)));
            Assert.Contains(answer.Actions, action => action.Kind == AssistantAnswerActionKind.MarkCorrect);
            Assert.Contains(answer.Actions, action => action.Kind == AssistantAnswerActionKind.ViewRawData);

            var correct = answer.Actions.First(action => action.Kind == AssistantAnswerActionKind.MarkCorrect);
            await vm.RunAnswerActionCommand.ExecuteAsync(correct);
            Assert.True(correct.IsSelected);
            Assert.Single(feedback.Snapshot());
            Assert.Equal(AssistantFeedbackStore.VerdictCorrect, feedback.Snapshot()[0].Verdict);

            var raw = answer.Actions.First(action => action.Kind == AssistantAnswerActionKind.ViewRawData);
            await vm.RunAnswerActionCommand.ExecuteAsync(raw);
            Assert.True(vm.HasDetail);
            Assert.Equal(AssistantUiVocabulary.RawDataTitle, vm.DetailTitle);
        }
        finally
        {
            if (Directory.Exists(feedbackDir)) Directory.Delete(feedbackDir, recursive: true);
        }
    }

    [Fact]
    public async Task SessionStore_PersistsAndRestoresMultiSessionConversations()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "kanban_session_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var dbPath = Path.Combine(tempDir, "sessions.db");
            var store = new AssistantSessionStore(dbPath);
            var chat = new TextOnlyChat("好的");
            var context = new AssistantContextStore(() => "1号注塑机");
            var engine = new StubQueryEngine("今天产量 120 件。");

            var tick = Now;
            var vm1 = new AssistantViewModel(chat, context, localQuery: engine, clock: () => tick, sessionStore: store);
            await vm1.AskQuestionAsync("今天产量多少");
            Assert.Single(vm1.Sessions);
            Assert.Equal(2, vm1.Messages.Count);

            tick = tick.AddMinutes(1);
            vm1.NewSessionCommand.Execute(null);
            Assert.Empty(vm1.Messages);
            await vm1.AskQuestionAsync("当前设备状态");
            Assert.Equal(2, vm1.Sessions.Count);

            // 模拟重启应用：用同一个 store 重新构造 ViewModel，应自动恢复最近会话并能切换历史会话
            var vm2 = new AssistantViewModel(chat, context, localQuery: engine, clock: () => tick, sessionStore: store);
            Assert.Equal(2, vm2.Sessions.Count);
            Assert.Equal(2, vm2.Messages.Count);
            Assert.Equal("当前设备状态", vm2.Messages[0].Text);

            var older = vm2.Sessions.First(s => s.Title.Contains("今天产量", StringComparison.Ordinal));
            vm2.SelectSessionCommand.Execute(older);
            Assert.Equal("今天产量多少", vm2.Messages[0].Text);

            vm2.DeleteSessionCommand.Execute(older);
            Assert.Single(vm2.Sessions);
            Assert.Empty(vm2.Messages);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task FollowUpSuggestions_And_Regenerate_WorkEndToEnd()
    {
        var chat = new TextOnlyChat("好的");
        var context = new AssistantContextStore(() => "1号注塑机");
        var engine = new StubQueryEngine("今天产量 120 件。");
        var vm = new AssistantViewModel(chat, context, localQuery: engine, clock: () => Now);

        await vm.AskQuestionAsync("今天产量多少");

        Assert.True(vm.HasFollowUpSuggestions);
        Assert.NotEmpty(vm.FollowUpSuggestions);

        var answer = Assert.Single(vm.Messages, turn => !turn.IsUser);
        Assert.True(vm.RegenerateCommand.CanExecute(answer));
        await vm.RegenerateCommand.ExecuteAsync(answer);

        Assert.Equal(2, vm.Messages.Count);
        Assert.Single(vm.Messages, turn => !turn.IsUser);
    }

    private sealed class StubQueryEngine(string answer) : IAssistantQueryEngine
    {
        public string Answer(DateTime now, string question, string? selectedDeviceName, CancellationToken cancellationToken)
            => answer;
    }

    private sealed class StubFactSheet(string body) : IAssistantFactSheet
    {
        public string ReadSection(string kind, DateTime now, string? selectedDeviceName, string? periodText,
            string? deviceName, AssistantEvidenceStore? evidence = null) => body;
    }

    private sealed class TextOnlyChat(string text) : ILocalLlamaChatClient
    {
        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => Task.FromResult(text);

        public async IAsyncEnumerable<string> StreamAsync(LlmEndpoint endpoint, string system, string user,
            CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield return text;
        }

        public async IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint,
            IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools,
            bool allowTools,
            CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield return new AssistantChatDelta(text, null);
        }
    }
}
