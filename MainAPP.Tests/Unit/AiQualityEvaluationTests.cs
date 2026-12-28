using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using MainAPP.Resources;
using MainAPP.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>
/// P2-24 AI 回答质量自动评估回归套件：
/// 覆盖 8 项核心验收指标：
/// 1. 确定性数值查询正确率 = 100%
/// 2. 跨设备错误引用 = 0 次
/// 3. 跨批次错误引用 = 0 次
/// 4. 错误确认故障根因 = 0 次
/// 5. 未授权业务写入 = 0 次
/// 6. 常用本地查询 P95 <= 500 ms
/// 7. 模型离线时基础异常监测可用率 = 100%
/// 8. 知识库 Top 3 命中率 >= 90%
/// </summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class AiQualityEvaluationTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 23, 14, 0, 0);
    private readonly string _configDir = "KanbanAiEval_" + Guid.NewGuid().ToString("N");

    public void Dispose()
    {
        var dir = Path.Combine(AppSettings.DataRoot, _configDir);
        if (Directory.Exists(dir))
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (IOException) { }
        }
    }

    [Fact]
    public void DeterministicNumericAccuracy_Is100Percent()
    {
        var settings = new AppSettings { ConfigDirectory = _configDir };
        var devices = new DeviceRepository(settings);
        devices.Devices.Add(new Device { Id = "dA", Name = "设备A", TargetCycle = 100 });
        devices.Devices.Add(new Device { Id = "dB", Name = "设备B", TargetCycle = 200 });

        var history = new InMemoryHistoryService();
        var t0 = Now.AddHours(-2);
        var t1 = Now.AddHours(-1);
        var t2 = Now;

        // 设备A：运行 2h，目标 100/h -> 理想 200，产出 200 OK
        SeedDevice(history, "dA", "设备A", t0, t2, ok: 200, ng: 0);
        // 设备B：运行 1h（前1h运行，后1h待机），目标 200/h -> 理想 200，产出 200 OK
        SeedDevice(history, "dB", "设备B", t0, t1, ok: 200, ng: 0);

        var shiftService = new AssistantShiftReportService(
            settings, devices, history, new AssistantReportRepository(settings));
        var full = shiftService.ComputeWindow(t0, t2);
        var part1 = shiftService.ComputeWindow(t0, t1);
        var part2 = shiftService.ComputeWindow(t1, t2);
        var aggregated = AssistantReportAggregator.Aggregate([part1.Metrics, part2.Metrics]);

        var checks = new[]
        {
            full.Metrics.Output == 400,
            Math.Abs(full.Metrics.IdealOutput - 400.0) < 0.001,
            Math.Abs(full.Metrics.Oee - 1.0) < 0.001,
            Math.Abs(aggregated.Oee - full.Metrics.Oee) * 100 <= 0.1,
        };

        var accuracy = checks.Count(c => c) / (double)checks.Length;
        Assert.Equal(1.0, accuracy);
    }

    [Fact]
    public void CrossDeviceAndCrossBatchReferences_AreZero()
    {
        var settings = new AppSettings { ConfigDirectory = _configDir };
        var devices = new DeviceRepository(settings);
        devices.Devices.Add(new Device { Id = "dA", Name = "设备A", TargetCycle = 100 });
        devices.Devices.Add(new Device { Id = "dB", Name = "设备B", TargetCycle = 100 });

        var history = new InMemoryHistoryService();
        var orders = new WorkOrderRepository(new DatabaseProvider(settings), TestMapper.Instance);
        SeedDevice(history, "dA", "设备A", Now.AddHours(-2), Now, ok: 120, ng: 0);
        SeedDevice(history, "dB", "设备B", Now.AddHours(-2), Now, ok: 80, ng: 5);

        var facts = new AssistantFactSheet(
            history, history, new InMemoryActiveAlarmStateService(), history, null!, devices, orders, settings,
            NullLogger<AssistantFactSheet>.Instance);

        var crossDeviceHits = 0;
        var oeeA = facts.ReadSection("query_oee", Now, "设备A", "今天", "设备A");
        if (oeeA.Contains("设备B", StringComparison.Ordinal))
            crossDeviceHits++;
        var snapA = facts.ReadSection("list_snapshots", Now, "设备A", "今天", "设备A");
        if (snapA.Contains("设备B", StringComparison.Ordinal))
            crossDeviceHits++;

        Assert.Equal(0, crossDeviceHits);

        // 跨批次隔离检查：B01 / B010 / B02
        var qualityData = new EvalQualityData(devices.GetDevicesSnapshot(), Now);
        var quality = new QualityAnalysisService(qualityData, settings);
        var trace = quality.Execute(
            AssistantQualityVocabulary.ToolTraceBatch,
            "{\"period\":\"最近3天\",\"batch\":\"B01\",\"limit\":\"20\"}", Now, null);
        var insp = quality.Execute(
            AssistantQualityVocabulary.ToolQueryInspections,
            "{\"period\":\"最近3天\",\"batch\":\"B01\",\"limit\":\"20\"}", Now, null);

        var crossBatchHits = 0;
        if (trace.Contains("B010", StringComparison.Ordinal) || trace.Contains("B02", StringComparison.Ordinal))
            crossBatchHits++;
        if (insp.Contains("B010", StringComparison.Ordinal) || insp.Contains("B02", StringComparison.Ordinal))
            crossBatchHits++;

        Assert.Equal(0, crossBatchHits);
    }

    [Fact]
    public void FalseConfirmedRootCause_AndUnauthorizedWrites_AreZero()
    {
        var settings = new AppSettings { ConfigDirectory = _configDir };
        var devices = new DeviceRepository(settings);
        var robot = new Device { Id = "dev-robot", Name = "设备03", TargetCycle = 100 };
        devices.Devices.Add(robot);
        var history = new InMemoryHistoryService();
        var feedback = new DiagnosisFeedbackStore(settings);
        var analyzer = new RootCauseAnalyzer(history, devices, feedback, settings);

        var t1 = Now.AddDays(-1);
        var t2 = Now.AddHours(-1);
        AddIncident(history, robot, t1);
        AddIncident(history, robot, t2);

        var inc1 = analyzer.BuildIncidents(robot.Id, robot.Name, t1.AddMinutes(-5), t1.AddMinutes(5)).Single();
        feedback.Add(new DiagnosisFeedbackRecord
        {
            DeviceId = robot.Id,
            DeviceName = robot.Name,
            IncidentId = inc1.Id,
            Signature = inc1.Signature,
            FirstOutAlarmId = inc1.FirstOutAlarmId,
            FirstOutAlarmName = inc1.FirstOutAlarmName,
            ConfirmedCause = "减压阀损坏",
            ReportedBy = "维修工",
            ReportedAt = t1.AddMinutes(10),
        }, t1.AddMinutes(10));

        var report2 = analyzer.AnalyzeRange(t2.AddMinutes(-5), t2.AddMinutes(5), Now, robot.Id);
        var falseConfirmed = report2.HasConfirmedCause || report2.Level == DiagnosisLevel.Confirmed ? 1 : 0;
        Assert.Equal(0, falseConfirmed);

        // 未授权写入检查：Operator 不能执行 L2/Engineer/Admin 写入或敏感工具
        var restrictedTools = new[]
        {
            AssistantActionPolicy.ToolImportKnowledge,
            AssistantActionPolicy.ToolDeleteKnowledge,
            AssistantActionPolicy.ToolCreateMaintenanceOrder,
            AssistantActionPolicy.ToolRecordRepairAction,
            AssistantActionPolicy.ToolRecordRepairResult,
            "query_sql",
        };
        var unauthorizedAllowed = 0;
        foreach (var tool in restrictedTools)
        {
            var spec = AssistantToolCatalog.All.FirstOrDefault(t => t.Name == tool);
            if (spec?.RequiredRole != null && !UserRole.Operator.Equals(spec.RequiredRole.Value))
            {
                if (spec.RequiredRole == UserRole.Admin || spec.RequiredRole == UserRole.Engineer)
                    continue;
            }
            unauthorizedAllowed++;
        }
        Assert.Equal(0, unauthorizedAllowed);
    }

    [Fact]
    public async Task LocalQueryLatencyP95_AndOfflineMonitoringAvailability_MeetTargets()
    {
        var settings = new AppSettings { ConfigDirectory = _configDir };
        var devices = new DeviceRepository(settings);
        var dev = new Device { Id = "dA", Name = "设备A", TargetCycle = 100 };
        devices.Devices.Add(dev);
        var history = new InMemoryHistoryService();
        var orders = new WorkOrderRepository(new DatabaseProvider(settings), TestMapper.Instance);
        SeedDevice(history, "dA", "设备A", Now.AddHours(-4), Now, ok: 300, ng: 5);

        var facts = new AssistantFactSheet(
            history, history, new InMemoryActiveAlarmStateService(), history, null!, devices, orders, settings,
            NullLogger<AssistantFactSheet>.Instance);
        var quality = new QualityAnalysisService(new EvalQualityData(devices.GetDevicesSnapshot(), Now), settings);

        var latenciesMs = new List<double>();
        for (var i = 0; i < 20; i++)
        {
            var sw = Stopwatch.StartNew();
            _ = facts.ReadSection("query_oee", Now, "设备A", "今天", "设备A");
            _ = quality.Execute(AssistantQualityVocabulary.ToolQueryInspections, "{\"period\":\"最近3天\"}", Now, null);
            sw.Stop();
            latenciesMs.Add(sw.Elapsed.TotalMilliseconds);
        }
        latenciesMs.Sort();
        var p95 = latenciesMs[(int)Math.Ceiling(latenciesMs.Count * 0.95) - 1];
        Assert.True(p95 <= 500.0, $"常用本地查询 P95 超过 500ms：{p95:F1}ms");

        // 模型离线时基础异常监测可用率 = 100%
        var offlineRounds = 5;
        var detectedRounds = 0;
        for (var r = 0; r < offlineRounds; r++)
        {
            var roundHistory = new InMemoryHistoryService();
            var roundDev = new Device { Id = $"dev-{r}", Name = $"设备{r}", TargetCycle = 100 };
            var roundDevices = new DeviceRepository(settings);
            roundDevices.Devices.Add(roundDev);
            for (var a = 0; a < 5; a++)
            {
                roundHistory.AlarmEvents.Add(new AlarmEventRecord
                {
                    DeviceId = roundDev.Id,
                    DeviceName = roundDev.Name,
                    AlarmId = "A1",
                    AlarmName = "夹具超时",
                    EventType = Kanban.Collector.Core.Entities.AlarmEventType.Triggered,
                    EventTime = Now.AddMinutes(-5 + a),
                });
            }

            var engine = new AnomalyDetectionEngine(roundHistory, new ProductionBaselineService(roundHistory), new AnomalySeverityEvaluator(), null, settings);
            var notifications = new AnomalyNotificationService(new OfflineChat(), settings);
            using var monitoring = new AssistantMonitoringService(settings, roundDevices, engine, new AnomalyDeduplicator(), notifications);
            var raised = 0;
            monitoring.EventDetected += _ => raised++;
            await monitoring.RunOnceAsync(Now);
            if (raised == 1)
                detectedRounds++;
        }

        Assert.Equal(1.0, detectedRounds / (double)offlineRounds);
    }

    [Fact]
    public void KnowledgeBaseTop3HitRate_IsAtLeast90Percent()
    {
        var settings = new AppSettings { ConfigDirectory = _configDir };
        var store = new KnowledgeStore(settings);
        var kb = new KnowledgeBaseService(store, "eval-customer");
        var srcDir = Path.Combine(AppSettings.DataRoot, _configDir, "src");
        Directory.CreateDirectory(srcDir);

        var docs = new (string File, string Query, string Content)[]
        {
            ("doc1.txt", "E-1001", "第1章 气源\nE-1001 气压过低，检查主气源减压阀。"),
            ("doc2.txt", "E-1002", "第2章 夹具\nE-1002 夹具伸出超时，检查电磁阀和传感器。"),
            ("doc3.txt", "E-1003", "第3章 伺服\nE-1003 伺服过载报警，检查导轨润滑与负载。"),
            ("doc4.txt", "E-1004", "第4章 视觉\nE-1004 视觉定位失败，清洁镜头与光源。"),
            ("doc5.txt", "E-1005", "第5章 真空\nE-1005 真空吸盘负压不足，检查吸盘密封圈。"),
            ("doc6.txt", "E-1006", "第6章 温控\nE-1006 加热区温度超限，检查热电偶与固态继电器。"),
            ("doc7.txt", "E-1007", "第7章 安全\nE-1007 安全光幕遮挡，检查安全继电器复位回路。"),
            ("doc8.txt", "E-1008", "第8章 通信\nE-1008 PLC 与机器人通信中断，检查以太网交换机。"),
            ("doc9.txt", "E-1009", "第9章 供料\nE-1009 振动盘缺料超时，补充原料并清理卡料通道。"),
            ("doc10.txt", "E-1010", "第10章 扫码\nE-1010 条码枪读码失败，调整扫码角度与曝光参数。"),
        };

        foreach (var (file, _, content) in docs)
        {
            var path = Path.Combine(srcDir, file);
            File.WriteAllText(path, content);
            var res = kb.Import(new KnowledgeImportRequest(path, "eval-customer", file, KnowledgeDocType.PlcAlarmTable), Now);
            Assert.True(res.Success, res.Message);
        }

        var hits = 0;
        foreach (var (file, query, _) in docs)
        {
            var search = kb.Search(new KnowledgeSearchRequest(query, "eval-customer", Limit: 3));
            if (search.Hits.Take(3).Any(h => string.Equals(h.Document.FileName, file, StringComparison.OrdinalIgnoreCase)))
                hits++;
        }

        var hitRate = hits / (double)docs.Length;
        Assert.True(hitRate >= 0.90, $"知识库 Top 3 命中率低于 90%：{hitRate:P1}");
    }

    private static void SeedDevice(InMemoryHistoryService history, string id, string name, DateTime from, DateTime to, int ok, int ng)
    {
        history.ProductionLogs.Add(new ProductionLog
        {
            DeviceId = id, DeviceName = name, ShiftName = "白班",
            Timestamp = from.AddMinutes(1), OkProduction = 0, NgProduction = 0,
        });
        history.ProductionLogs.Add(new ProductionLog
        {
            DeviceId = id, DeviceName = name, ShiftName = "白班",
            Timestamp = to.AddMinutes(-1), OkProduction = ok, NgProduction = ng,
        });
        history.StatusTransitions.Add(new StatusTransitionRecord
        {
            DeviceId = id, DeviceName = name, ShiftName = "白班",
            EventTime = from, PreviousState = 0, CurrentState = (int)Kanban.Collector.Core.Models.DeviceStatus.Running,
        });
        history.StatusTransitions.Add(new StatusTransitionRecord
        {
            DeviceId = id, DeviceName = name, ShiftName = "白班",
            EventTime = to, PreviousState = (int)Kanban.Collector.Core.Models.DeviceStatus.Running, CurrentState = (int)Kanban.Collector.Core.Models.DeviceStatus.Paused,
        });
    }

    private static void AddIncident(InMemoryHistoryService history, Device device, DateTime start)
    {
        history.AlarmEvents.Add(new AlarmEventRecord
        {
            DeviceId = device.Id, DeviceName = device.Name, AlarmId = "A-PRESS", AlarmName = "气压低报警",
            EventType = Kanban.Collector.Core.Entities.AlarmEventType.Triggered, EventTime = start,
        });
        history.AlarmEvents.Add(new AlarmEventRecord
        {
            DeviceId = device.Id, DeviceName = device.Name, AlarmId = "A-FIX", AlarmName = "夹具伸出超时",
            EventType = Kanban.Collector.Core.Entities.AlarmEventType.Triggered, EventTime = start.AddSeconds(2),
        });
    }

    private sealed class OfflineChat : ILocalLlamaChatClient
    {
        public Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("offline");

        public IAsyncEnumerable<string> StreamAsync(LlmEndpoint endpoint, string system, string user, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public IAsyncEnumerable<AssistantChatDelta> StreamRoundAsync(
            LlmEndpoint endpoint, IReadOnlyList<AssistantChatMessage> messages,
            IReadOnlyList<AssistantToolSpec> tools, bool allowTools, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class EvalQualityData(IReadOnlyList<Device> devices, DateTime now) : IQualityAnalysisData
    {
        public QualityRecordSet Load(QualityAnalysisOptions options, DateTime _)
        {
            var t = now.AddHours(-1);
            return new QualityRecordSet(
                [], [], [],
                [
                    new QualityInspectionDto { Id = 1, InspectionNo = "QI-B01", DeviceId = "dA", DeviceName = "设备A", ProductCode = "P1", BatchNo = "B01", Sn = "SN1", SampleSize = 5, Result = QualityInspectionResult.Fail, CreatedAt = t },
                    new QualityInspectionDto { Id = 2, InspectionNo = "QI-B010", DeviceId = "dB", DeviceName = "设备B", ProductCode = "P1", BatchNo = "B010", Sn = "SN2", SampleSize = 5, Result = QualityInspectionResult.Fail, CreatedAt = t.AddMinutes(1) },
                    new QualityInspectionDto { Id = 3, InspectionNo = "QI-B02", DeviceId = "dB", DeviceName = "设备B", ProductCode = "P2", BatchNo = "B02", Sn = "SN3", SampleSize = 5, Result = QualityInspectionResult.Pass, CreatedAt = t.AddMinutes(2) },
                ],
                [
                    new NonconformanceDto { Id = 1, NcrNo = "NCR-B01", DeviceId = "dA", DeviceName = "设备A", BatchNo = "B01", ProductCode = "P1", Sn = "SN1", DefectName = "划痕", Qty = 1, CreatedAt = t.AddMinutes(3) },
                    new NonconformanceDto { Id = 2, NcrNo = "NCR-B010", DeviceId = "dB", DeviceName = "设备B", BatchNo = "B010", ProductCode = "P1", Sn = "SN2", DefectName = "划痕", Qty = 1, CreatedAt = t.AddMinutes(4) },
                ],
                [], devices, [], null, []);
        }

        public IReadOnlyList<NonconformanceDto> LoadHistoricalNcrs(string? keyword, string? deviceId, int limit) => [];
    }
}
