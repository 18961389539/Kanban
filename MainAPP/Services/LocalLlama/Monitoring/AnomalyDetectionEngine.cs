using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;
using Serilog;
using OfflineCauseKind = Kanban.Contracts.Enums.OfflineCause;

namespace MainAPP.Services;

/// <summary>
/// 主动异常检测引擎：本地 C# 规则 + 统计计算，不调用大模型、不依赖 UI 线程。
/// 输入为设备快照、运行时快照与只读历史数据；输出成立的异常事件与基线不可用提示。
/// </summary>
public sealed class AnomalyDetectionEngine
{
    private readonly IHistoryService _history;
    private readonly ProductionBaselineService _baselines;
    private readonly AnomalySeverityEvaluator _severity;
    private readonly WorkOrderRepository? _workOrders;
    private readonly AppSettings? _settings;

    public AnomalyDetectionEngine(
        IHistoryService history,
        ProductionBaselineService baselines,
        AnomalySeverityEvaluator? severity = null,
        WorkOrderRepository? workOrders = null,
        AppSettings? settings = null)
    {
        _history = history;
        _baselines = baselines;
        _severity = severity ?? new AnomalySeverityEvaluator();
        _workOrders = workOrders;
        _settings = settings;
    }

    public AnomalyEvaluation Evaluate(
        Device device,
        DeviceRuntime? runtime,
        DateTime now,
        AnomalyMonitoringSettings settings,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (device is null || string.IsNullOrEmpty(device.Id))
            return AnomalyEvaluation.Empty;

        var shift = ResolveShift(now);
        var shiftName = shift?.Name ?? string.Empty;
        var (shiftStart, shiftEnd) = shift?.ResolveRange(now) ?? (now.Date, now.Date.AddDays(1));
        var thresholds = settings.ResolveThresholds(device, shiftName);
        var runningOrder = _workOrders?.GetRunningByDevice(device.Id);
        var inChangeover = runningOrder?.StartedAt is { } startedAt
            && settings.Exclusions.ExcludeChangeover
            && (now - startedAt).TotalMinutes < Math.Max(0, settings.Exclusions.ChangeoverMinutes);

        if (settings.Exclusions.IsExcludedAt(now, inChangeover))
            return AnomalyEvaluation.Empty;

        var alignedEnd = FloorTo(now, TimeSpan.FromMinutes(15));
        var context = new EvaluationContext(
            device,
            runtime,
            now,
            thresholds,
            shiftName,
            shiftStart,
            shiftEnd,
            runningOrder,
            alignedEnd);

        var events = new List<AnomalyEvent>();
        var notices = new List<BaselineNotice>();

        RunRule(settings, AnomalyRuleKind.ProductionDrop, () => CheckProductionDrop(context), events, notices);
        RunRule(settings, AnomalyRuleKind.CycleTimeIncrease, () => CheckCycleTimeIncrease(context), events, notices);
        RunRule(settings, AnomalyRuleKind.OeeDrop, () => CheckOeeDrop(context), events, notices);
        RunRule(settings, AnomalyRuleKind.AlarmFrequency, () => CheckAlarmFrequency(context), events, notices);
        RunRule(settings, AnomalyRuleKind.LongDowntime, () => CheckLongDowntime(context), events, notices);
        RunRule(settings, AnomalyRuleKind.MicroStops, () => CheckMicroStops(context), events, notices);
        RunRule(settings, AnomalyRuleKind.YieldDrop, () => CheckYieldDrop(context), events, notices);
        RunRule(settings, AnomalyRuleKind.WorkOrderBehind, () => CheckWorkOrderBehind(context), events, notices);
        RunRule(settings, AnomalyRuleKind.CommunicationLoss, () => CheckCommunicationLoss(context), events, notices);
        RunRule(settings, AnomalyRuleKind.DataFrozen, () => CheckDataFrozen(context), events, notices);

        return new AnomalyEvaluation(events, notices);
    }

    private void RunRule(
        AnomalyMonitoringSettings settings,
        AnomalyRuleKind rule,
        Func<(IReadOnlyList<AnomalyEvent> Events, BaselineNotice? Notice)> check,
        List<AnomalyEvent> events,
        List<BaselineNotice> notices)
    {
        if (!settings.IsRuleEnabled(rule))
            return;
        try
        {
            var (ruleEvents, notice) = check();
            if (ruleEvents.Count > 0)
                events.AddRange(ruleEvents);
            if (notice is not null)
                notices.Add(notice);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Anomaly rule {Rule} failed", rule);
        }
    }

    // ──────────── 10 类检测规则 ────────────

    private (IReadOnlyList<AnomalyEvent> Events, BaselineNotice? Notice) CheckProductionDrop(EvaluationContext ctx)
    {
        var thresholds = ctx.Thresholds;
        var windowStart = ctx.Now.AddMinutes(-thresholds.ProductionWindowMinutes);
        var actual = _baselines.TryComputeWindowProduction(ctx.Device.Id, windowStart, ctx.Now);
        if (actual is null)
            return ([], null);

        var baseline = _baselines.ComputeProductionBaseline(
            ctx.Device.Id,
            ctx.AlignedWindowStart(thresholds.ProductionWindowMinutes),
            ctx.AlignedEnd,
            thresholds.BaselineLookbackDays,
            thresholds.BaselineMinSamples);
        if (!baseline.IsSufficient || baseline.Value <= 0)
            return ([], BuildNotice(ctx, AnomalyRuleKind.ProductionDrop, baseline));

        var dropPercent = (baseline.Value - actual.Value) / baseline.Value * 100.0;
        if (dropPercent < thresholds.ProductionDropPercent)
            return ([], null);

        var evidence = new List<string>
        {
            AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceWindow, windowStart.ToString("HH:mm"), ctx.Now.ToString("HH:mm")),
            AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceBaselineSamples, baseline.SampleCount),
        };
        var topAlarm = DescribeTopAlarm(ctx.Device.Id, windowStart, ctx.Now);
        if (topAlarm is not null)
            evidence.Add(topAlarm);

        var evt = BuildEvent(
            ctx,
            AnomalyRuleKind.ProductionDrop,
            dropPercent,
            "production",
            AssistantMonitoringVocabulary.Format(
                AssistantMonitoringVocabulary.SummaryProductionDrop,
                thresholds.ProductionWindowMinutes,
                actual.Value,
                Math.Round(baseline.Value, 1),
                dropPercent),
            [
                new AnomalyMetric(AssistantMonitoringVocabulary.MetricActualProduction, actual.Value, baseline.Value, AssistantMonitoringVocabulary.UnitPieces),
            ],
            evidence,
            windowStart,
            ctx.Now);
        return ([evt], null);
    }

    private (IReadOnlyList<AnomalyEvent> Events, BaselineNotice? Notice) CheckCycleTimeIncrease(EvaluationContext ctx)
    {
        var thresholds = ctx.Thresholds;
        var windowStart = ctx.Now.AddMinutes(-thresholds.ProductionWindowMinutes);
        var metrics = _baselines.ComputeRangeMetrics(ctx.Device.Id, windowStart, ctx.Now, ctx.Device.TargetCycle);
        if (metrics.Total <= 0 || metrics.RunSeconds <= 0)
            return ([], null);

        var baseline = _baselines.ComputeCycleTimeBaseline(
            ctx.Device.Id,
            ctx.AlignedWindowStart(thresholds.ProductionWindowMinutes),
            ctx.AlignedEnd,
            thresholds.BaselineLookbackDays,
            thresholds.BaselineMinSamples);
        if (!baseline.IsSufficient || baseline.Value <= 0)
            return ([], BuildNotice(ctx, AnomalyRuleKind.CycleTimeIncrease, baseline));

        var currentCycle = metrics.RunSeconds / metrics.Total;
        var increasePercent = (currentCycle - baseline.Value) / baseline.Value * 100.0;
        if (increasePercent < thresholds.CycleTimeIncreasePercent)
            return ([], null);

        var evt = BuildEvent(
            ctx,
            AnomalyRuleKind.CycleTimeIncrease,
            increasePercent,
            "cycle",
            AssistantMonitoringVocabulary.Format(
                AssistantMonitoringVocabulary.SummaryCycleTimeIncrease,
                thresholds.ProductionWindowMinutes,
                currentCycle,
                baseline.Value,
                increasePercent),
            [
                new AnomalyMetric(AssistantMonitoringVocabulary.MetricCycleCurrent, currentCycle, baseline.Value, AssistantMonitoringVocabulary.UnitSeconds),
            ],
            [
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceWindow, windowStart.ToString("HH:mm"), ctx.Now.ToString("HH:mm")),
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceBaselineSamples, baseline.SampleCount),
            ],
            windowStart,
            ctx.Now);
        return ([evt], null);
    }

    private (IReadOnlyList<AnomalyEvent> Events, BaselineNotice? Notice) CheckOeeDrop(EvaluationContext ctx)
    {
        var thresholds = ctx.Thresholds;
        if (ctx.Device.TargetCycle <= 0)
            return ([], null);
        if ((ctx.Now - ctx.ShiftStart).TotalMinutes < 30)
            return ([], null);

        var metrics = _baselines.ComputeRangeMetrics(ctx.Device.Id, ctx.ShiftStart, ctx.Now, ctx.Device.TargetCycle);
        double currentOee;
        if (metrics.Total > 0 && metrics.RunSeconds > 0)
        {
            currentOee = metrics.Oee;
        }
        else if (ctx.Runtime is { } runtime && runtime.TotalOkProduction + runtime.TotalNgProduction > 0 && runtime.RunTime > 0)
        {
            currentOee = runtime.Oee;
        }
        else
        {
            return ([], null);
        }

        var baseline = _baselines.ComputeOeeBaseline(
            ctx.Device.Id,
            ctx.ShiftStart,
            ctx.ShiftEnd,
            ctx.Device.TargetCycle,
            thresholds.BaselineLookbackDays,
            thresholds.BaselineMinSamples);
        if (!baseline.IsSufficient)
            return ([], BuildNotice(ctx, AnomalyRuleKind.OeeDrop, baseline));

        var currentPercent = currentOee * 100.0;
        var baselinePercent = baseline.Value * 100.0;
        var dropPoints = baselinePercent - currentPercent;
        if (dropPoints < thresholds.OeeDropPoints)
            return ([], null);

        var evt = BuildEvent(
            ctx,
            AnomalyRuleKind.OeeDrop,
            dropPoints,
            "oee",
            AssistantMonitoringVocabulary.Format(
                AssistantMonitoringVocabulary.SummaryOeeDrop,
                currentPercent,
                baselinePercent,
                dropPoints),
            [
                new AnomalyMetric(AssistantMonitoringVocabulary.MetricOeeCurrent, currentPercent, baselinePercent, AssistantMonitoringVocabulary.UnitPercent),
            ],
            [
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceWindow, ctx.ShiftStart.ToString("HH:mm"), ctx.Now.ToString("HH:mm")),
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceBaselineSamples, baseline.SampleCount),
            ],
            ctx.ShiftStart,
            ctx.Now);
        return ([evt], null);
    }

    private (IReadOnlyList<AnomalyEvent> Events, BaselineNotice? Notice) CheckAlarmFrequency(EvaluationContext ctx)
    {
        var thresholds = ctx.Thresholds;
        var windowStart = ctx.Now.AddMinutes(-thresholds.AlarmWindowMinutes);
        var alarms = _history.QueryAlarmEvents(windowStart, ctx.Now, ctx.Device.Id);
        var triggered = alarms.Where(item => item.EventType == AlarmEventType.Triggered).ToList();
        if (triggered.Count == 0)
            return ([], null);

        var events = new List<AnomalyEvent>();
        foreach (var group in triggered.GroupBy(item => string.IsNullOrEmpty(item.AlarmId) ? item.AlarmName : item.AlarmId))
        {
            var count = group.Count();
            if (count < thresholds.AlarmRepeatCount)
                continue;
            var name = group.Select(item => item.AlarmName).LastOrDefault(item => !string.IsNullOrEmpty(item));
            if (string.IsNullOrEmpty(name))
                name = group.Key;
            var evt = BuildEvent(
                ctx,
                AnomalyRuleKind.AlarmFrequency,
                count,
                $"alarm|{group.Key}",
                AssistantMonitoringVocabulary.Format(
                    AssistantMonitoringVocabulary.SummaryAlarmFrequency,
                    thresholds.AlarmWindowMinutes,
                    name,
                    count),
                [
                    new AnomalyMetric(AssistantMonitoringVocabulary.MetricAlarmCount, count, thresholds.AlarmRepeatCount, AssistantMonitoringVocabulary.UnitTimes),
                ],
                [
                    AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceAlarmName, name),
                    AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceWindow, windowStart.ToString("HH:mm"), ctx.Now.ToString("HH:mm")),
                ],
                windowStart,
                ctx.Now);
            events.Add(evt);
        }
        return (events, null);
    }

    private (IReadOnlyList<AnomalyEvent> Events, BaselineNotice? Notice) CheckLongDowntime(EvaluationContext ctx)
    {
        var thresholds = ctx.Thresholds;
        var state = ResolveCurrentState(ctx.Device.Id, ctx.Runtime, ctx.Now);
        if (state is null)
            return ([], null);
        var info = state.Value;
        if (info.State == (int)DeviceStatus.Running)
            return ([], null);
        // 通信中断由通信异常规则单独处理，避免同一事件重复提醒。
        if (info.State == (int)DeviceStatus.Offline && info.OfflineCause == (int)OfflineCauseKind.CommsLost)
            return ([], null);

        var minutes = (ctx.Now - info.Since).TotalMinutes;
        if (minutes < thresholds.LongDowntimeMinutes)
            return ([], null);

        var stateName = AssistantMonitoringVocabulary.StateName(info.State);
        var evt = BuildEvent(
            ctx,
            AnomalyRuleKind.LongDowntime,
            minutes,
            $"downtime|{info.State}",
            AssistantMonitoringVocabulary.Format(
                AssistantMonitoringVocabulary.SummaryLongDowntime,
                stateName,
                minutes,
                info.Since.ToString("HH:mm")),
            [
                new AnomalyMetric(AssistantMonitoringVocabulary.MetricDowntimeMinutes, minutes, thresholds.LongDowntimeMinutes, AssistantMonitoringVocabulary.UnitMinutes),
            ],
            [
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceState, stateName),
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceWindow, info.Since.ToString("HH:mm"), ctx.Now.ToString("HH:mm")),
            ],
            info.Since,
            ctx.Now);
        return ([evt], null);
    }

    private (IReadOnlyList<AnomalyEvent> Events, BaselineNotice? Notice) CheckMicroStops(EvaluationContext ctx)
    {
        var thresholds = ctx.Thresholds;
        var windowStart = ctx.Now.AddMinutes(-thresholds.MicroStopWindowMinutes);
        var current = _baselines.CountMicroStops(ctx.Device.Id, windowStart, ctx.Now, thresholds.MicroStopMaxSeconds);
        if (current < thresholds.MicroStopMinCount)
            return ([], null);

        var baseline = _baselines.ComputeMicroStopBaseline(
            ctx.Device.Id,
            ctx.AlignedWindowStart(thresholds.MicroStopWindowMinutes),
            ctx.AlignedEnd,
            thresholds.MicroStopMaxSeconds,
            thresholds.BaselineLookbackDays,
            thresholds.BaselineMinSamples);
        if (!baseline.IsSufficient)
            return ([], BuildNotice(ctx, AnomalyRuleKind.MicroStops, baseline));

        var required = Math.Max(thresholds.MicroStopMinCount, baseline.Value * thresholds.MicroStopMultiplier);
        if (current < required)
            return ([], null);

        var ratio = baseline.Value > 0 ? current / baseline.Value : current;
        var evt = BuildEvent(
            ctx,
            AnomalyRuleKind.MicroStops,
            ratio,
            "micro",
            AssistantMonitoringVocabulary.Format(
                AssistantMonitoringVocabulary.SummaryMicroStops,
                thresholds.MicroStopWindowMinutes,
                current,
                baseline.Value,
                ratio),
            [
                new AnomalyMetric(AssistantMonitoringVocabulary.MetricMicroStops, current, baseline.Value, AssistantMonitoringVocabulary.UnitTimes),
            ],
            [
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceWindow, windowStart.ToString("HH:mm"), ctx.Now.ToString("HH:mm")),
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceBaselineSamples, baseline.SampleCount),
            ],
            windowStart,
            ctx.Now);
        return ([evt], null);
    }

    private (IReadOnlyList<AnomalyEvent> Events, BaselineNotice? Notice) CheckYieldDrop(EvaluationContext ctx)
    {
        var thresholds = ctx.Thresholds;
        var metrics = _baselines.ComputeRangeMetrics(ctx.Device.Id, ctx.ShiftStart, ctx.Now, ctx.Device.TargetCycle);
        var ok = metrics.Ok;
        var ng = metrics.Ng;
        if (ok + ng < thresholds.YieldMinSamples)
        {
            if (ctx.Runtime is { } runtime
                && runtime.TotalOkProduction + runtime.TotalNgProduction >= thresholds.YieldMinSamples)
            {
                ok = runtime.TotalOkProduction;
                ng = runtime.TotalNgProduction;
            }
            else
            {
                return ([], null);
            }
        }

        var total = ok + ng;
        if (total <= 0)
            return ([], null);
        var currentYield = ok * 100.0 / total;
        var baseline = _baselines.ComputeYieldBaseline(
            ctx.Device.Id,
            ctx.ShiftStart,
            ctx.ShiftEnd,
            thresholds.YieldMinSamples,
            thresholds.BaselineLookbackDays,
            thresholds.BaselineMinSamples);
        if (!baseline.IsSufficient)
            return ([], BuildNotice(ctx, AnomalyRuleKind.YieldDrop, baseline));

        var dropPoints = baseline.Value - currentYield;
        if (dropPoints < thresholds.YieldDropPoints)
            return ([], null);

        var evt = BuildEvent(
            ctx,
            AnomalyRuleKind.YieldDrop,
            dropPoints,
            "yield",
            AssistantMonitoringVocabulary.Format(
                AssistantMonitoringVocabulary.SummaryYieldDrop,
                currentYield,
                total,
                baseline.Value,
                dropPoints),
            [
                new AnomalyMetric(AssistantMonitoringVocabulary.MetricYieldCurrent, currentYield, baseline.Value, AssistantMonitoringVocabulary.UnitPercent),
            ],
            [
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceWindow, ctx.ShiftStart.ToString("HH:mm"), ctx.Now.ToString("HH:mm")),
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceBaselineSamples, baseline.SampleCount),
            ],
            ctx.ShiftStart,
            ctx.Now);
        return ([evt], null);
    }

    private (IReadOnlyList<AnomalyEvent> Events, BaselineNotice? Notice) CheckWorkOrderBehind(EvaluationContext ctx)
    {
        var thresholds = ctx.Thresholds;
        var order = ctx.RunningOrder;
        if (order is null || order.TargetQuantity <= 0)
            return ([], null);
        if (order.PlannedStart == default || order.PlannedEnd <= order.PlannedStart)
            return ([], null);

        var effectiveStart = order.StartedAt ?? order.PlannedStart;
        if (ctx.Now <= effectiveStart)
            return ([], null);
        var span = order.PlannedEnd - effectiveStart;
        if (span.TotalSeconds <= 0)
            return ([], null);

        var summary = WorkOrderProductionSummaryCalculator.Calculate(order, _history);
        var produced = summary.OkCount + summary.NgCount;
        var expectedRatio = Math.Clamp((ctx.Now - effectiveStart).TotalSeconds / span.TotalSeconds, 0, 1);
        var actualRatio = Math.Clamp((double)produced / order.TargetQuantity, 0, 1.5);
        var behindPoints = (expectedRatio - actualRatio) * 100.0;
        if (behindPoints < thresholds.WorkOrderBehindPercent)
            return ([], null);

        var orderNo = string.IsNullOrEmpty(order.OrderNo) ? order.Id.ToString() : order.OrderNo;
        var evt = BuildEvent(
            ctx,
            AnomalyRuleKind.WorkOrderBehind,
            behindPoints,
            $"workorder|{orderNo}",
            AssistantMonitoringVocabulary.Format(
                AssistantMonitoringVocabulary.SummaryWorkOrderBehind,
                orderNo,
                expectedRatio * 100.0,
                actualRatio * 100.0,
                behindPoints,
                produced,
                order.TargetQuantity),
            [
                new AnomalyMetric(AssistantMonitoringVocabulary.MetricWorkOrderActual, actualRatio * 100.0, expectedRatio * 100.0, AssistantMonitoringVocabulary.UnitPercent),
            ],
            [
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceWorkOrder, orderNo, order.ProductName),
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceWindow, effectiveStart.ToString("HH:mm"), order.PlannedEnd.ToString("HH:mm")),
            ],
            effectiveStart,
            ctx.Now);
        return ([evt], null);
    }

    private (IReadOnlyList<AnomalyEvent> Events, BaselineNotice? Notice) CheckCommunicationLoss(EvaluationContext ctx)
    {
        var thresholds = ctx.Thresholds;
        var state = ResolveCurrentState(ctx.Device.Id, ctx.Runtime, ctx.Now);
        if (state is null)
            return ([], null);
        var info = state.Value;
        if (info.State != (int)DeviceStatus.Offline || info.OfflineCause != (int)OfflineCauseKind.CommsLost)
            return ([], null);

        var seconds = (ctx.Now - info.Since).TotalSeconds;
        if (seconds < thresholds.CommunicationLossSeconds)
            return ([], null);

        var evt = BuildEvent(
            ctx,
            AnomalyRuleKind.CommunicationLoss,
            seconds,
            "comm",
            AssistantMonitoringVocabulary.Format(
                AssistantMonitoringVocabulary.SummaryCommunicationLoss,
                (int)Math.Round(seconds)),
            [
                new AnomalyMetric(AssistantMonitoringVocabulary.MetricOfflineSeconds, seconds, thresholds.CommunicationLossSeconds, AssistantMonitoringVocabulary.UnitSeconds),
            ],
            [
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceState, AssistantMonitoringVocabulary.StateOffline),
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceWindow, info.Since.ToString("HH:mm:ss"), ctx.Now.ToString("HH:mm:ss")),
            ],
            info.Since,
            ctx.Now);
        return ([evt], null);
    }

    private (IReadOnlyList<AnomalyEvent> Events, BaselineNotice? Notice) CheckDataFrozen(EvaluationContext ctx)
    {
        var thresholds = ctx.Thresholds;
        var latest = _history.QueryLatestProductionLog(ctx.Now.AddHours(-24), ctx.Now, ctx.Device.Id, null);
        if (latest is null)
            return ([], null);
        var ageSeconds = (ctx.Now - latest.Timestamp).TotalSeconds;
        if (ageSeconds <= thresholds.DataFrozenSeconds)
            return ([], null);

        var evt = BuildEvent(
            ctx,
            AnomalyRuleKind.DataFrozen,
            ageSeconds,
            "frozen",
            AssistantMonitoringVocabulary.Format(
                AssistantMonitoringVocabulary.SummaryDataFrozen,
                (int)Math.Round(ageSeconds)),
            [
                new AnomalyMetric(AssistantMonitoringVocabulary.MetricDataAgeSeconds, ageSeconds, thresholds.DataFrozenSeconds, AssistantMonitoringVocabulary.UnitSeconds),
            ],
            [
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceLastUpdate, latest.Timestamp.ToString("HH:mm:ss")),
                AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.EvidenceWindow, latest.Timestamp.ToString("HH:mm:ss"), ctx.Now.ToString("HH:mm:ss")),
            ],
            latest.Timestamp,
            ctx.Now);
        return ([evt], null);
    }

    // ──────────── 辅助 ────────────

    private ShiftConfig? ResolveShift(DateTime now)
    {
        var shifts = _settings?.GetShiftsSnapshot();
        if (shifts is null || shifts.Count == 0)
            return null;
        return shifts.FirstOrDefault(shift => shift.Contains(now.TimeOfDay));
    }

    private static DateTime FloorTo(DateTime value, TimeSpan interval)
    {
        var ticks = interval.Ticks;
        return new DateTime(value.Ticks - value.Ticks % ticks, value.Kind);
    }

    private string? DescribeTopAlarm(string deviceId, DateTime from, DateTime to)
    {
        try
        {
            var alarms = _history.QueryAlarmEvents(from, to, deviceId);
            var top = alarms
                .Where(item => item.EventType == AlarmEventType.Triggered)
                .GroupBy(item => string.IsNullOrEmpty(item.AlarmName) ? item.AlarmId : item.AlarmName)
                .OrderByDescending(group => group.Count())
                .FirstOrDefault();
            if (top is null)
                return null;
            return AssistantMonitoringVocabulary.Format(
                AssistantMonitoringVocabulary.EvidenceTopAlarm,
                top.Count(),
                top.Key);
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "DescribeTopAlarm failed for {DeviceId}", deviceId);
            return null;
        }
    }

    /// <summary>
    /// 解析当前状态及开始时刻。优先使用运行时状态（实时），历史转换记录用于确定起始时间。
    /// 无任何状态数据时返回 null（不臆造停机）。
    /// </summary>
    private CurrentStateInfo? ResolveCurrentState(string deviceId, DeviceRuntime? runtime, DateTime now)
    {
        var from = now.AddHours(-6);
        var transitions = _history.QueryStatusTransitions(deviceId, from, now);
        var latestBefore = _history.GetLatestStatusBefore(deviceId, from);
        if (runtime is null && transitions.Count == 0 && latestBefore is null)
            return null;

        var state = runtime?.StatusWord
            ?? (transitions.Count > 0 ? transitions[^1].CurrentState : latestBefore!.CurrentState);
        var cause = runtime is not null
            ? (int)runtime.OfflineCause
            : (transitions.Count > 0 ? transitions[^1].OfflineCause : latestBefore?.OfflineCause ?? 0);

        DateTime? since = null;
        for (var i = transitions.Count - 1; i >= 0; i--)
        {
            if (transitions[i].CurrentState == state)
            {
                since = transitions[i].EventTime;
                break;
            }
        }
        if (since is null)
        {
            if (latestBefore is not null && latestBefore.CurrentState == state)
                since = latestBefore.EventTime;
            else if (transitions.Count > 0)
                since = transitions[^1].EventTime;
        }
        if (since is null)
            return null;
        return new CurrentStateInfo(state, cause, since.Value);
    }

    private AnomalyEvent BuildEvent(
        EvaluationContext ctx,
        AnomalyRuleKind rule,
        double magnitude,
        string signature,
        string summary,
        IReadOnlyList<AnomalyMetric> metrics,
        IReadOnlyList<string> evidence,
        DateTime windowStart,
        DateTime windowEnd)
    {
        var ruleName = AssistantMonitoringVocabulary.RuleName(rule);
        return new AnomalyEvent
        {
            Rule = rule,
            DeviceId = ctx.Device.Id,
            DeviceName = ctx.Device.Name,
            DetectedAt = ctx.Now,
            WindowStart = windowStart,
            WindowEnd = windowEnd,
            Severity = _severity.Evaluate(rule, magnitude),
            Title = AssistantMonitoringVocabulary.Format(AssistantMonitoringVocabulary.TitleFormat, ctx.Device.Name, ruleName),
            Summary = summary,
            Explanation = AssistantMonitoringVocabulary.FallbackExplanation(rule),
            Signature = signature,
            Metrics = metrics,
            Evidence = evidence,
            ActionQuestion = AssistantMonitoringVocabulary.Format(
                AssistantMonitoringVocabulary.ActionQuestionTemplate,
                ctx.Device.Name,
                ruleName),
        };
    }

    private static BaselineNotice BuildNotice(EvaluationContext ctx, AnomalyRuleKind rule, BaselineResult baseline)
        => new(
            rule,
            ctx.Device.Id,
            ctx.Device.Name,
            baseline.SampleCount,
            baseline.RequiredSamples,
            AssistantMonitoringVocabulary.FormatBaselineNotice(baseline.SampleCount, baseline.RequiredSamples),
            ctx.Now);

    private readonly record struct CurrentStateInfo(int State, int OfflineCause, DateTime Since);

    private sealed record EvaluationContext(
        Device Device,
        DeviceRuntime? Runtime,
        DateTime Now,
        AnomalyThresholds Thresholds,
        string ShiftName,
        DateTime ShiftStart,
        DateTime ShiftEnd,
        WorkOrder? RunningOrder,
        DateTime AlignedEnd)
    {
        public DateTime AlignedWindowStart(int minutes) => AlignedEnd.AddMinutes(-minutes);
    }
}
