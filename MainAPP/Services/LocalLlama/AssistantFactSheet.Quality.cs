using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Metrics;
using LicenseManager.Models;
using LicenseManager.Services;
using MainAPP.Models;
using OfflineCause = Kanban.Contracts.Enums.OfflineCause;
using MainAPP.ViewModels;
using Microsoft.Extensions.Logging;

namespace MainAPP.Services;

/// <summary>按领域拆分：Quality。</summary>
public sealed partial class AssistantFactSheet
{
    private string DefectSection(
        IReadOnlyList<Device> devices,
        DateTime from,
        DateTime to,
        string period,
        AssistantEvidenceStore? evidence = null)
    {
        var facts = new List<(string DeviceName, string DefectName, int Count, string Severity)>();
        foreach (var device in devices)
        {
            var bounds = _defects.QueryWindowBounds(from, to, device.Id);
            var points = bounds
                .Select(row => new DefectHistoryPoint(row.DefectId, row.DefectName, row.Timestamp, row.Count, row.ShiftName))
                .ToList();
            foreach (var pair in DefectWindowMetrics.ComputeIncrements(points, from, to))
            {
                if (pair.Value <= 0 || string.IsNullOrWhiteSpace(device.Name))
                    continue;
                var sample = bounds.LastOrDefault(row => row.DefectId == pair.Key);
                var name = sample?.DefectName;
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                facts.Add((device.Name.Trim(), name.Trim(), pair.Value, SeverityText(sample!.Severity)));
            }
        }

        if (facts.Count == 0)
            return $"{period}没有新增缺陷件数。";
        var shown = facts
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.DeviceName, StringComparer.Ordinal)
            .Select(item => $"{item.DeviceName} {DefectPiece(item.DefectName, item.Severity, item.Count)}");
        if (evidence != null)
        {
            var source = MainAPP.Resources.AssistantEvidenceText.SourceDefect;
            var collected = DateTime.Now;
            foreach (var item in facts)
                evidence.Add(new AssistantEvidence("", evidence.ResolveDevice(item.DeviceName) ?? item.DeviceName,
                    AssistantMetric.DefectCount, item.Count, AssistantUnit.Piece, from, to, source, collected));
        }

        return $"{period}缺陷新增（窗口差分，不是累计末值）：{string.Join("；", shown)}。";
    }

    private static DateTime LogStart(DateTime today, IReadOnlyList<WorkOrder> orders)
    {
        var from = today.AddDays(-2);
        // 候选：进行中工单 + 今天已完成工单的开始时间（回放需要已完成工单从开工起的生产日志）。
        var earliest = orders
            .Where(order => order.StartedAt is DateTime
                && (order.Status == WorkOrderStatus.Running
                    || (order.Status == WorkOrderStatus.Completed && order.CompletedAt >= today)))
            .Select(order => order.StartedAt!.Value)
            .DefaultIfEmpty(from)
            .Min();
        if (earliest.AddHours(-1) < from)
            from = earliest.AddHours(-1);
        var floor = today.AddDays(-7);
        return from < floor ? floor : from;
    }

    private string OrderSection(DateTime now, IReadOnlyList<Device> devices, IReadOnlyList<string> ids)
    {
        var names = devices.Select(device => device.Id).ToHashSet(StringComparer.Ordinal);
        var orders = _orders.GetSnapshot().Where(order => names.Contains(order.DeviceId)).ToList();
        Dictionary<string, List<ProductionLog>>? production = null;
        Dictionary<string, List<StatusTransitionRecord>>? transitions = null;
        if (ids.Count > 0)
        {
            var logStart = LogStart(now.Date, orders);
            production = _production.QueryProductionLogsBatchStrict(logStart, now, ids);
            transitions = _status.QueryStatusTransitionsBatchStrict(logStart, now, ids);
        }
        var runtimes = new Dictionary<string, DeviceRuntime>(StringComparer.Ordinal);
        foreach (var runtime in _devices.GetRuntimesSnapshot())
            runtimes[runtime.DeviceId] = runtime;
        var lines = new List<string> { "工单看的是现在的状态，不是问句那段历史。" };
        lines.AddRange(OrderLines(now, orders, production, transitions, runtimes));
        return string.Join("\n", lines);
    }

    private string BarcodeSection(DateTime from, DateTime to, string period)
    {
        if (_serials == null)
            return $"{period}没有条码记录。";
        var (total, items) = _serials.QueryByTimeRange(null, from, to, 1, MaxListedRows);
        var lines = SerialLines(items, period).ToList();
        if (total > items.Count)
            lines.Add("还有更多条码，这次没有全部列出。");
        return string.Join("\n", lines);
    }

    private IEnumerable<string> OrderLines(
        DateTime now,
        IReadOnlyList<WorkOrder> orders,
        IReadOnlyDictionary<string, List<ProductionLog>>? productionLogs,
        IReadOnlyDictionary<string, List<StatusTransitionRecord>>? transitions,
        IReadOnlyDictionary<string, DeviceRuntime> runtimes)
    {
        var today = now.Date;
        var running = orders.Where(order => order.Status == WorkOrderStatus.Running).ToList();
        var finished = orders
            .Where(order => order.Status is WorkOrderStatus.Completed or WorkOrderStatus.Aborted
                && order.CompletedAt >= today)
            .ToList();
        if (running.Count == 0)
            yield return "没有进行中的工单。";
        var predictedAny = false;
        foreach (var order in running)
        {
            var progress = "";
            if (order.StartedAt is DateTime started && productionLogs != null)
            {
                productionLogs.TryGetValue(order.DeviceId, out var logs);
                var (orderOk, orderNg) = WindowOutput(logs ?? [], started, now);
                progress = $"，从 {started:yyyy-MM-dd HH:mm} 到现在窗口合格 {orderOk} 件，不良 {orderNg} 件";
                if (order.TargetQuantity > 0)
                {
                    var rate = Math.Min(1.0, WorkOrderSchedule.AchievementRate(orderOk, order.TargetQuantity));
                    var left = Math.Max(0, order.TargetQuantity - orderOk);
                    progress += left == 0
                        ? $"，完成率 {Percent(rate)}，合格数已达到目标"
                        : $"，完成率 {Percent(rate)}，还差 {left} 件";
                    progress += SchedulePhrase(order, orderOk, now);
                }
            }

            yield return $"进行中工单 {order.OrderNo}，{order.DeviceName}，产品 {Blank(order.ProductName)}，目标 {order.TargetQuantity} 件{progress}。";

            if (order.StartedAt is DateTime predictionStart
                && productionLogs != null
                && order.TargetQuantity > 0)
            {
                runtimes.TryGetValue(order.DeviceId, out var runtime);
                var prediction = PredictDelay(order, predictionStart, now, productionLogs, transitions, runtime, runtime?.StatusWord);
                if (prediction is { CanPredict: true })
                {
                    yield return DelayPredictionText(order, prediction, now);
                    predictedAny = true;
                }
            }
        }

        if (predictedAny)
            yield return $"延期预测口径：速度取最近 {RecentSpeedWindowMinutes:0} 分钟实际观测（停机算在窗口内），没有观测时退回开工以来平均、再退回额定产能；良率低的工单按良率折算需投产件数；区间取观测速度的最好和最慢，额定产能只作乐观上界。换型时间当前未建模，按 0 计。";

        if (running.Any(order => order.StartedAt != null && order.TargetQuantity > 0 && productionLogs != null))
            yield return "工单完成率是合格数除以目标，和工单页同一套。不良数不计入完成率。";
        if (running.Any(order => order.StartedAt != null && order.TargetQuantity > 0 && order.PlannedEnd > order.PlannedStart && productionLogs != null))
            yield return "相对计划的偏差是完成率减去计划时间进度，小于 -10% 算进度落后。这和本班已过百分之几不是同一套。";

        if (finished.Count == 0)
            yield return "今天没有已结束的工单。";
        foreach (var order in finished)
        {
            var state = order.Status == WorkOrderStatus.Completed ? "已完成" : "已中止";
            var pieces = order.CompletedOkCount is int ok && order.CompletedNgCount is int ng
                ? $"，合格 {ok} 件，不良 {ng} 件"
                : "";
            yield return $"今天{state}工单 {order.OrderNo}，{order.DeviceName}，产品 {Blank(order.ProductName)}{pieces}。";
        }

        foreach (var line in ReplayLines(now, orders, productionLogs, transitions, runtimes))
            yield return line;

        var names = running.Concat(finished)
            .Select(order => order.ProductName?.Trim())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        yield return names.Count == 0
            ? "今天工单上没有产品名称。"
            : $"今天工单上的产品名称：{string.Join("、", names)}。这是种类，不是件数。";
    }

    /// <summary>最近速度观测窗口（分钟）。</summary>
    private const double RecentSpeedWindowMinutes = 30;

    /// <summary>
    /// 为工单组装延期预测输入并调用纯预测器。reference 为预测基准时刻（直播用 now，回放用 checkpoint）。
    /// deviceStatusWord 由调用方决定：直播用运行时快照当前状态，回放用 checkpoint 时刻的历史状态。
    /// </summary>
    private WorkOrderDelayPrediction? PredictDelay(
        WorkOrder order,
        DateTime started,
        DateTime reference,
        IReadOnlyDictionary<string, List<ProductionLog>> productionLogs,
        IReadOnlyDictionary<string, List<StatusTransitionRecord>>? transitions,
        DeviceRuntime? runtime,
        int? deviceStatusWord)
    {
        var elapsed = reference - started;
        if (elapsed.TotalSeconds <= 0)
            return null;

        productionLogs.TryGetValue(order.DeviceId, out var logs);
        var (ok, ng) = WindowOutput(logs ?? [], started, reference);

        var recentSpeed = WindowSpeedPerHour(logs ?? [], reference.AddMinutes(-RecentSpeedWindowMinutes), reference);
        var sinceStartSpeed = elapsed.TotalHours > 0 ? (ok + ng) / elapsed.TotalHours : 0;

        return WorkOrderDelayPredictor.Predict(new WorkOrderDelayPredictionInput
        {
            TargetQuantity = order.TargetQuantity,
            CompletedOk = ok,
            CompletedNg = ng,
            RecentSpeedPerHour = recentSpeed,
            SinceStartSpeedPerHour = sinceStartSpeed,
            TargetCycle = runtime?.TargetCycle ?? 0,
            DowntimeRatio = DowntimeRatio(order.DeviceId, started, reference, transitions),
            QualityRate = OeeCalculator.CalculateQualityRate(ok, ng),
            RemainingShiftSeconds = RemainingShiftSeconds(reference),
            ChangeoverMinutes = 0,
            DeviceStatusWord = deviceStatusWord,
            PlannedEnd = order.PlannedEnd,
            Now = reference,
        });
    }

    /// <summary>
    /// 窗口内实际生产速度（件/小时）= 窗口差分件数 ÷ 实际快照跨度。
    /// 跨度起点：同班次实例基线时间戳（无基线时取窗口内首条）；终点：窗口内末条。无差分或跨度非正返回 0。
    /// </summary>
    private static double WindowSpeedPerHour(IReadOnlyList<ProductionLog> logs, DateTime from, DateTime to)
    {
        if (to <= from)
            return 0;
        var ordered = logs.OrderBy(log => log.Timestamp).ToList();
        var inWindow = ordered.Where(log => log.Timestamp >= from && log.Timestamp <= to).ToList();
        if (inWindow.Count == 0)
            return 0;
        var baseline = ordered.Where(log => log.Timestamp < from).ToList();
        var baselineLog = HistoryQueryHelper.FindBaselineBeforeWindow(baseline, inWindow[0].ShiftName);
        var (ok, ng) = HistoryQueryHelper.SumWindowProduction(inWindow, baseline, from);
        var pieces = ok + ng;
        if (pieces <= 0)
            return 0;

        var spanStart = baselineLog?.Timestamp ?? inWindow[0].Timestamp;
        var spanHours = (inWindow[^1].Timestamp - spanStart).TotalHours;
        if (spanHours <= 0)
            return 0;
        return pieces / spanHours;
    }

    /// <summary>
    /// 停机比例 =（报警 + 待机 + 离线）÷ 总时长，按 [from, to] 内的状态转换计算。
    /// 转换记录预过滤到 [from, to]（CalculateStateDurations 不截断超过 to 的转换）；
    /// 起点状态取 from 前最近一条，缺省按运行。总时长非正返回 0。
    /// </summary>
    private double DowntimeRatio(
        string deviceId,
        DateTime from,
        DateTime to,
        IReadOnlyDictionary<string, List<StatusTransitionRecord>>? transitions)
    {
        List<StatusTransitionRecord> deviceTransitions = [];
        if (transitions != null && transitions.TryGetValue(deviceId, out var deviceStatuses))
            deviceTransitions = deviceStatuses
                .Where(record => record.EventTime >= from && record.EventTime <= to)
                .ToList();

        var initialState = (int)DeviceStatus.Running;
        var lastBefore = _status.GetLatestStatusBefore(deviceId, from);
        if (lastBefore != null)
            initialState = lastBefore.CurrentState;

        var durations = OeeCalculator.CalculateStateDurations(deviceTransitions, from, to, initialState);
        var total = durations.RunTime + durations.AlarmTime + durations.PausedTime + durations.OfflineTime;
        if (total <= 0)
            return 0;
        var downtime = durations.AlarmTime + durations.PausedTime + durations.OfflineTime;
        return Math.Clamp(downtime / total, 0, 1);
    }

    /// <summary>reference 时刻所在班次的剩余有效秒数；无班次或已过班次结束返回 0。</summary>
    private double RemainingShiftSeconds(DateTime reference)
    {
        var (_, start, end) = ShiftConfigResolver.ResolveCurrentShift(_settings.GetShiftsSnapshot(), reference);
        if (start == default || end == default)
            return 0;
        var remaining = (end - reference).TotalSeconds;
        return remaining > 0 ? remaining : 0;
    }

    private static string DelayPredictionText(WorkOrder order, WorkOrderDelayPrediction prediction, DateTime reference)
    {
        var risk = prediction.HasDelayRisk ? "存在延期风险" : "目前无延期风险";
        var speedSource = prediction.SpeedSource switch
        {
            WorkOrderSpeedSource.RecentWindow => $"最近 {RecentSpeedWindowMinutes:0} 分钟速度",
            WorkOrderSpeedSource.SinceStart => "开工以来平均速度",
            WorkOrderSpeedSource.TargetCycle => "额定产能",
            _ => "无可用速度",
        };
        var confidence = prediction.Confidence switch
        {
            WorkOrderPredictionConfidence.High => "可信度高",
            WorkOrderPredictionConfidence.Medium => "可信度中",
            _ => "可信度低",
        };
        var range = prediction.EarliestCompletion is DateTime earliest
            && prediction.LatestCompletion is DateTime latest
            && earliest != latest
            ? $"，区间 {PredictionTime(earliest, reference)}~{PredictionTime(latest, reference)}"
            : "";
        var delayPhrase = prediction.DelayMinutes is int delay
            ? delay > 0
                ? $"计划完成 {PredictionTime(order.PlannedEnd, reference)}，预计延期 {delay} 分钟"
                : delay < 0
                    ? $"计划完成 {PredictionTime(order.PlannedEnd, reference)}，预计提前 {-delay} 分钟"
                    : $"计划完成 {PredictionTime(order.PlannedEnd, reference)}，预计准点"
            : "计划完成时间未设置，不计算延期";
        var estimatedText = prediction.EstimatedCompletion is DateTime estimated
            ? PredictionTime(estimated, reference)
            : "无法预测";
        var factorText = DelayFactorText(prediction.Factors);
        var factorPhrase = factorText.Length > 0 ? $"主要影响因素：{factorText}。" : "";
        return $"延期预测 {order.OrderNo}：{risk}。订单 {order.TargetQuantity} 件，已完成 {prediction.CompletedOk} 件，剩余 {prediction.RemainingQuantity} 件；当前有效产能 {prediction.EffectiveSpeedPerHour:0.#} 件/小时（{speedSource}，{confidence}），预计完成 {estimatedText}{range}，{delayPhrase}。{factorPhrase}";
    }

    private static string DelayFactorText(WorkOrderDelayFactor factors)
    {
        if (factors == WorkOrderDelayFactor.None)
            return "";
        var names = new List<string>();
        if (factors.HasFlag(WorkOrderDelayFactor.SpeedBelowTarget))
            names.Add("速度低于额定");
        if (factors.HasFlag(WorkOrderDelayFactor.HighDowntime))
            names.Add("停机比例高");
        if (factors.HasFlag(WorkOrderDelayFactor.LowQuality))
            names.Add("良率偏低");
        if (factors.HasFlag(WorkOrderDelayFactor.DeviceNotRunning))
            names.Add("设备未在运行");
        if (factors.HasFlag(WorkOrderDelayFactor.ShiftTimeInsufficient))
            names.Add("本班剩余时间不足");
        return string.Join("、", names);
    }

    private static string PredictionTime(DateTime time, DateTime reference)
    {
        if (time == default)
            return "未设置";
        return time.Date == reference.Date
            ? $"{time:HH:mm}"
            : $"{time:MM-dd HH:mm}";
    }

    /// <summary>
    /// 历史回放：对今天已完成的工单（不含已中止），在运行时长 75% 的 checkpoint 时刻重跑预测，
    /// 用预测完成时间对比实际完成时间，评估预测误差。运行时长不足 30 分钟的工单不参与。
    /// </summary>
    private IEnumerable<string> ReplayLines(
        DateTime now,
        IReadOnlyList<WorkOrder> orders,
        IReadOnlyDictionary<string, List<ProductionLog>>? productionLogs,
        IReadOnlyDictionary<string, List<StatusTransitionRecord>>? transitions,
        IReadOnlyDictionary<string, DeviceRuntime> runtimes)
    {
        if (productionLogs == null)
        {
            yield return "今天没有可回放的工单。";
            yield break;
        }

        var today = now.Date;
        var candidates = orders
            .Where(order => order.Status == WorkOrderStatus.Completed
                && order.CompletedAt >= today
                && order.StartedAt is DateTime
                && order.CompletedAt is DateTime
                && order.TargetQuantity > 0)
            .ToList();
        if (candidates.Count == 0)
        {
            yield return "今天没有可回放的工单。";
            yield break;
        }

        var samples = new List<WorkOrderDelayReplaySample>();
        var shortRuns = 0;
        foreach (var order in candidates)
        {
            var started = order.StartedAt!.Value;
            var completed = order.CompletedAt!.Value;
            var checkpoint = WorkOrderDelayReplay.CheckpointTime(started, completed);
            if (checkpoint == null)
            {
                shortRuns++;
                continue;
            }

            runtimes.TryGetValue(order.DeviceId, out var runtime);
            var statusWord = _status.GetLatestStatusBefore(order.DeviceId, checkpoint.Value)?.CurrentState;
            var prediction = PredictDelay(order, started, checkpoint.Value, productionLogs, transitions, runtime, statusWord);
            if (prediction is { CanPredict: true, EstimatedCompletion: DateTime estimated })
                samples.Add(new WorkOrderDelayReplaySample(estimated, completed));
        }

        if (samples.Count == 0)
        {
            yield return shortRuns > 0
                ? $"今天没有满足回放条件的已完成工单：{shortRuns} 单运行时长不足 {WorkOrderDelayReplay.MinRunMinutes:0} 分钟。"
                : "今天没有可回放的工单。";
            yield break;
        }

        var stats = WorkOrderDelayReplay.Evaluate(samples);
        yield return $"历史回放：今天按运行时长 {WorkOrderDelayReplay.CheckpointFraction * 100:0}% 重跑了 {stats.Samples} 个已完成工单，平均绝对误差 {stats.MeanAbsoluteErrorMinutes:0.0} 分钟，±{WorkOrderDelayReplay.HitWindowMinutes:0} 分钟内 {stats.WithinHitWindow} 单，最大绝对误差 {stats.MaxAbsoluteErrorMinutes:0.0} 分钟。这是预测当时的误差，用来评估预测的可信度。";
    }

    private static string SeverityText(DefectSeverity severity) => severity switch
    {
        DefectSeverity.Critical => "严重",
        DefectSeverity.Major => "一般",
        _ => "轻微",
    };

    private static string DefectPiece(string name, string severity, int count)
    {
        var level = string.IsNullOrWhiteSpace(severity) ? "" : severity.Trim() + " ";
        return $"{name.Trim()} {level}{count} 件";
    }

    private static string SchedulePhrase(WorkOrder order, int orderOk, DateTime now)
    {
        if (order.TargetQuantity <= 0 || order.PlannedEnd <= order.PlannedStart)
            return "";
        var rate = WorkOrderSchedule.AchievementRate(orderOk, order.TargetQuantity);
        var status = (Kanban.Contracts.Enums.WorkOrderStatus)(int)order.Status;
        var kind = WorkOrderSchedule.Classify(status, order.PlannedStart, order.PlannedEnd, rate, now);
        var deviation = WorkOrderSchedule.ProgressDeviation(status, order.PlannedStart, order.PlannedEnd, rate, now);
        return $"，相对计划：{ScheduleText(kind)}，偏差 {deviation * 100:0.0} 个百分点";
    }

    private static string ScheduleText(WorkOrderScheduleKind kind) => kind switch
    {
        WorkOrderScheduleKind.MetPendingComplete => "已达标待完成",
        WorkOrderScheduleKind.OverdueIncomplete => "已超期未完成",
        WorkOrderScheduleKind.Behind => "进度落后",
        WorkOrderScheduleKind.OnTrack => "正常生产",
        WorkOrderScheduleKind.CompletedMet => "已完成且达到目标",
        WorkOrderScheduleKind.CompletedShort => "已完成但未达目标",
        WorkOrderScheduleKind.Aborted => "已中止",
        _ => "正常生产",
    };

    private static IEnumerable<string> SerialLines(IReadOnlyList<SnEventRecord> serials, string period = "今天")
    {
        if (serials.Count == 0)
        {
            yield return $"{period}没有条码记录。";
            yield break;
        }

        foreach (var row in serials)
        {
            if (string.IsNullOrWhiteSpace(row.Sn))
                continue;
            var result = row.Result == 0 ? "合格" : "不良";
            yield return $"条码 {row.Sn.Trim()}，{Blank(row.DeviceName)}，{row.Timestamp:yyyy-MM-dd HH:mm}，{result}。";
        }
    }
}
