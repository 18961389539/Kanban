using Kanban.Contracts.Enums;
using Kanban.Contracts.Metrics;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>
/// 工单延期预测器（P1-04）纯计算单元测试。
/// 覆盖：示例场景、速度回退链、良率折算、预测区间、延期分钟舍入、五类风险因素阈值、边界夹取、换型、历史回放。
/// 所有时间使用过去的固定日期（2026-03-10），避免 OeeCalculator.CalculateStateDurations 的 DateTime.Now 截断影响。
/// </summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public class WorkOrderDelayPredictorTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 17, 0, 0);

    // ──────────────────────────── 示例场景 ────────────────────────────

    /// <summary>
    /// 用户示例：订单 5000、已完成 3820、最近速度 320 件/小时、开工以来 477.5、额定 400、
    /// 停机比例 0.25、良率 1.0、计划完成 20:00 → 预计完成 20:41:15、延期 41 分钟、因素仅"停机比例高"。
    /// </summary>
    [Fact]
    public void Predict_ExampleScenario_MatchesExpectedDelayReport()
    {
        var prediction = WorkOrderDelayPredictor.Predict(new WorkOrderDelayPredictionInput
        {
            TargetQuantity = 5000,
            CompletedOk = 3820,
            CompletedNg = 0,
            RecentSpeedPerHour = 320,
            SinceStartSpeedPerHour = 477.5,
            TargetCycle = 400,
            DowntimeRatio = 0.25,
            QualityRate = 1.0,
            RemainingShiftSeconds = 0,
            ChangeoverMinutes = 0,
            DeviceStatusWord = (int)DeviceStatus.Running,
            PlannedEnd = Now.Date.AddHours(20),
            Now = Now,
        });

        Assert.True(prediction.CanPredict);
        Assert.Equal(3820, prediction.CompletedOk);
        Assert.Equal(0, prediction.CompletedNg);
        Assert.Equal(1180, prediction.RemainingQuantity);
        Assert.Equal(1180.0, prediction.RequiredTotalPieces, 6);
        Assert.Equal(320.0, prediction.EffectiveSpeedPerHour, 6);
        Assert.Equal(WorkOrderSpeedSource.RecentWindow, prediction.SpeedSource);
        Assert.Equal(WorkOrderPredictionConfidence.High, prediction.Confidence);

        // 1180 ÷ 320 = 3.6875 小时（二进制精确）→ 17:00 + 3:41:15 = 20:41:15
        Assert.Equal(new DateTime(2026, 3, 10, 20, 41, 15), prediction.EstimatedCompletion);

        // 区间：观测 [320, 477.5]，best = max(477.5, 额定 400) = 477.5 → 19:28；worst = 320 → 20:41
        Assert.Equal(Now.AddHours(1180.0 / 477.5), prediction.EarliestCompletion);
        Assert.Equal(19, prediction.EarliestCompletion!.Value.Hour);
        Assert.Equal(28, prediction.EarliestCompletion!.Value.Minute);
        Assert.Equal(prediction.EstimatedCompletion, prediction.LatestCompletion);

        // (20:41:15 − 20:00) = 41.25 分钟 → AwayFromZero 舍入 = 41
        Assert.Equal(41, prediction.DelayMinutes);
        Assert.True(prediction.HasDelayRisk);

        // 320 不小于 400 × 0.8 = 320（严格小于才触发）→ 仅停机因素
        Assert.Equal(WorkOrderDelayFactor.HighDowntime, prediction.Factors);
    }

    // ──────────────────────────── 速度回退链 ────────────────────────────

    [Fact]
    public void Predict_RecentWindowSpeed_WinsAndIsHighConfidence()
    {
        var prediction = WorkOrderDelayPredictor.Predict(NeutralInput(recent: 300, sinceStart: 500, targetCycle: 400));

        Assert.True(prediction.CanPredict);
        Assert.Equal(300.0, prediction.EffectiveSpeedPerHour, 6);
        Assert.Equal(WorkOrderSpeedSource.RecentWindow, prediction.SpeedSource);
        Assert.Equal(WorkOrderPredictionConfidence.High, prediction.Confidence);
    }

    [Fact]
    public void Predict_FallsBackToSinceStartSpeed_WhenNoRecentObservation()
    {
        var prediction = WorkOrderDelayPredictor.Predict(NeutralInput(recent: 0, sinceStart: 250, targetCycle: 400));

        Assert.Equal(250.0, prediction.EffectiveSpeedPerHour, 6);
        Assert.Equal(WorkOrderSpeedSource.SinceStart, prediction.SpeedSource);
        Assert.Equal(WorkOrderPredictionConfidence.Medium, prediction.Confidence);
    }

    [Fact]
    public void Predict_FallsBackToTargetCycle_WhenNoObservation()
    {
        var prediction = WorkOrderDelayPredictor.Predict(NeutralInput(recent: 0, sinceStart: 0, targetCycle: 300));

        Assert.Equal(300.0, prediction.EffectiveSpeedPerHour, 6);
        Assert.Equal(WorkOrderSpeedSource.TargetCycle, prediction.SpeedSource);
        Assert.Equal(WorkOrderPredictionConfidence.Low, prediction.Confidence);
    }

    [Fact]
    public void Predict_NoSpeedSource_CannotPredictButEchoesCounters()
    {
        var prediction = WorkOrderDelayPredictor.Predict(NeutralInput(target: 1000, ok: 500, recent: 0, sinceStart: 0, targetCycle: 0));

        Assert.False(prediction.CanPredict);
        Assert.Equal(500, prediction.CompletedOk);
        Assert.Equal(500, prediction.RemainingQuantity);
        Assert.Equal(0.0, prediction.EffectiveSpeedPerHour, 6);
        Assert.Equal(WorkOrderSpeedSource.None, prediction.SpeedSource);
        Assert.Equal(WorkOrderPredictionConfidence.Low, prediction.Confidence);
        Assert.Null(prediction.EstimatedCompletion);
        Assert.Null(prediction.EarliestCompletion);
        Assert.Null(prediction.LatestCompletion);
        Assert.Null(prediction.DelayMinutes);
        Assert.False(prediction.HasDelayRisk);
        Assert.Equal(WorkOrderDelayFactor.None, prediction.Factors);
    }

    // ──────────────────────────── 良率折算 ────────────────────────────

    [Fact]
    public void Predict_QualityRate_ScalesRequiredPieces()
    {
        // 良率 0.75（二进制精确），剩余 750 → 需投产 1000 件，速度 100 → 10 小时
        var scaled = WorkOrderDelayPredictor.Predict(NeutralInput(target: 750, ok: 0, recent: 100, quality: 0.75));
        Assert.Equal(1000.0, scaled.RequiredTotalPieces, 6);
        Assert.Equal(Now.AddHours(10), scaled.EstimatedCompletion);

        // 良率 0（无质量数据）→ 按 1.0 处理，需投产 = 剩余
        var noQuality = WorkOrderDelayPredictor.Predict(NeutralInput(target: 750, ok: 0, recent: 100, quality: 0));
        Assert.Equal(750.0, noQuality.RequiredTotalPieces, 6);

        // 良率极低 → 夹到下限 0.01，剩余 1 → 需投产 100
        var tiny = WorkOrderDelayPredictor.Predict(NeutralInput(target: 1, ok: 0, recent: 100, quality: 0.001));
        Assert.Equal(100.0, tiny.RequiredTotalPieces, 6);
    }

    // ──────────────────────────── 预测区间 ────────────────────────────

    [Fact]
    public void Predict_Range_UsesObservedBestAndWorstWithRatedUpperBound()
    {
        // 目标 750、recent 300、sinceStart 500、额定 600
        // 观测 [300, 500]，best = max(500, 600) = 600，worst = 300；点估计用 recent 300
        var prediction = WorkOrderDelayPredictor.Predict(NeutralInput(
            target: 750, ok: 0, recent: 300, sinceStart: 500, targetCycle: 600));

        // 750 ÷ 300 = 2.5h → 19:30（二进制精确）
        Assert.Equal(Now.AddHours(2.5), prediction.EstimatedCompletion);
        // 乐观 750 ÷ 600 = 1.25h → 18:15；悲观 750 ÷ 300 = 2.5h → 19:30
        Assert.Equal(Now.AddHours(1.25), prediction.EarliestCompletion);
        Assert.Equal(Now.AddHours(2.5), prediction.LatestCompletion);
    }

    [Fact]
    public void Predict_Range_ConvergesWithoutMultipleSources()
    {
        // 单一观测源 → 区间收敛于点估计，不编造百分比
        var single = WorkOrderDelayPredictor.Predict(NeutralInput(target: 600, ok: 0, recent: 300));
        Assert.Equal(single.EstimatedCompletion, single.EarliestCompletion);
        Assert.Equal(single.EstimatedCompletion, single.LatestCompletion);

        // 仅额定产能 → 无观测，区间同样收敛
        var rated = WorkOrderDelayPredictor.Predict(NeutralInput(target: 600, ok: 0, recent: 0, sinceStart: 0, targetCycle: 300));
        Assert.Equal(rated.EstimatedCompletion, rated.EarliestCompletion);
        Assert.Equal(rated.EstimatedCompletion, rated.LatestCompletion);
    }

    // ──────────────────────────── 延期分钟 ────────────────────────────

    [Fact]
    public void Predict_DelayMinutes_RoundsAwayFromZeroAndHandlesSigns()
    {
        // 100 ÷ 140 小时 ≈ 42.857 分钟 → 舍入 43（远离 .5 边界，钉住舍入方向）
        var late = WorkOrderDelayPredictor.Predict(NeutralInput(
            target: 100, ok: 0, recent: 140, plannedEnd: Now));
        Assert.Equal(43, late.DelayMinutes);
        Assert.True(late.HasDelayRisk);

        // 提前：100 ÷ 600 小时 ≈ 10 分钟，计划 60 分钟后 → 提前 50 分钟
        var early = WorkOrderDelayPredictor.Predict(NeutralInput(
            target: 100, ok: 0, recent: 600, plannedEnd: Now.AddMinutes(60)));
        Assert.Equal(-50, early.DelayMinutes);
        Assert.False(early.HasDelayRisk);

        // 准点：150 ÷ 600 = 0.25 小时 = 15 分钟（精确），计划 15 分钟后 → 0
        var onTime = WorkOrderDelayPredictor.Predict(NeutralInput(
            target: 150, ok: 0, recent: 600, plannedEnd: Now.AddMinutes(15)));
        Assert.Equal(0, onTime.DelayMinutes);
        Assert.False(onTime.HasDelayRisk);

        // 未设计划完成时间 → 不计算延期
        var unplanned = WorkOrderDelayPredictor.Predict(NeutralInput(target: 100, ok: 0, recent: 100));
        Assert.Null(unplanned.DelayMinutes);
        Assert.False(unplanned.HasDelayRisk);
    }

    // ──────────────────────────── 风险因素阈值 ────────────────────────────

    [Fact]
    public void Predict_SpeedBelowTarget_UsesStrictLessThan()
    {
        // 速度 80 = 额定 100 × 0.8 → 不小于 → 不触发
        var boundary = WorkOrderDelayPredictor.Predict(NeutralInput(recent: 80, targetCycle: 100));
        Assert.Equal(WorkOrderDelayFactor.None, boundary.Factors);

        // 速度 79 < 80 → 触发
        var below = WorkOrderDelayPredictor.Predict(NeutralInput(recent: 79, targetCycle: 100));
        Assert.Equal(WorkOrderDelayFactor.SpeedBelowTarget, below.Factors);
    }

    [Fact]
    public void Predict_HighDowntime_ThresholdIsInclusive()
    {
        // 0.2 ≥ 0.2 → 触发
        var at = WorkOrderDelayPredictor.Predict(NeutralInput(recent: 100, downtime: 0.2));
        Assert.Equal(WorkOrderDelayFactor.HighDowntime, at.Factors);

        // 0.19 < 0.2 → 不触发
        var below = WorkOrderDelayPredictor.Predict(NeutralInput(recent: 100, downtime: 0.19));
        Assert.Equal(WorkOrderDelayFactor.None, below.Factors);
    }

    [Fact]
    public void Predict_LowQuality_StrictlyBelowWarningThreshold()
    {
        // 0.89 < 0.90 → 触发
        var low = WorkOrderDelayPredictor.Predict(NeutralInput(recent: 100, quality: 0.89));
        Assert.Equal(WorkOrderDelayFactor.LowQuality, low.Factors);

        // 0.90 不小于 0.90 → 不触发
        var atWarning = WorkOrderDelayPredictor.Predict(NeutralInput(recent: 100, quality: 0.90));
        Assert.Equal(WorkOrderDelayFactor.None, atWarning.Factors);

        // 0（无质量数据）→ 不触发
        var zero = WorkOrderDelayPredictor.Predict(NeutralInput(recent: 100, quality: 0));
        Assert.Equal(WorkOrderDelayFactor.None, zero.Factors);
    }

    [Fact]
    public void Predict_DeviceNotRunning_FlagsEveryNonRunningStatusWord()
    {
        // 离线 0 / 报警 2 / 待机 3 均触发
        foreach (var word in new[] { 0, 2, 3 })
        {
            var prediction = WorkOrderDelayPredictor.Predict(NeutralInput(recent: 100, statusWord: word));
            Assert.Equal(WorkOrderDelayFactor.DeviceNotRunning, prediction.Factors);
        }

        // 运行 1 → 不触发；未知 null → 不触发
        var running = WorkOrderDelayPredictor.Predict(NeutralInput(recent: 100, statusWord: (int)DeviceStatus.Running));
        Assert.Equal(WorkOrderDelayFactor.None, running.Factors);
        var unknown = WorkOrderDelayPredictor.Predict(NeutralInput(recent: 100, statusWord: null));
        Assert.Equal(WorkOrderDelayFactor.None, unknown.Factors);
    }

    [Fact]
    public void Predict_ShiftTimeInsufficient_OnlyWhenEstimateExceedsRemaining()
    {
        // 需 200 ÷ 100 = 2 小时；剩余班次 1 小时 → 预计完成超出 → 触发
        var tight = WorkOrderDelayPredictor.Predict(NeutralInput(target: 200, ok: 0, recent: 100, remainingShift: 3600));
        Assert.Equal(WorkOrderDelayFactor.ShiftTimeInsufficient, tight.Factors);

        // 剩余恰好 2 小时 → 预计完成等于边界（不严格大于）→ 不触发
        var exact = WorkOrderDelayPredictor.Predict(NeutralInput(target: 200, ok: 0, recent: 100, remainingShift: 7200));
        Assert.Equal(WorkOrderDelayFactor.None, exact.Factors);

        // 无班次信息（0）→ 不判定
        var unknown = WorkOrderDelayPredictor.Predict(NeutralInput(target: 200, ok: 0, recent: 100, remainingShift: 0));
        Assert.Equal(WorkOrderDelayFactor.None, unknown.Factors);
    }

    [Fact]
    public void Predict_AllFactors_CombineAsFlags()
    {
        // 速度 100 < 200×0.8、停机 0.25、良率 0.85、报警、班次剩余 10 分钟 < 预计 11.76 小时 → 五因素全触发
        var prediction = WorkOrderDelayPredictor.Predict(NeutralInput(
            target: 1000, ok: 0, recent: 100, targetCycle: 200, downtime: 0.25, quality: 0.85,
            statusWord: (int)DeviceStatus.Alarm, remainingShift: 600));

        var expected = WorkOrderDelayFactor.SpeedBelowTarget
            | WorkOrderDelayFactor.HighDowntime
            | WorkOrderDelayFactor.LowQuality
            | WorkOrderDelayFactor.DeviceNotRunning
            | WorkOrderDelayFactor.ShiftTimeInsufficient;
        Assert.Equal(expected, prediction.Factors);
    }

    // ──────────────────────────── 边界夹取与换型 ────────────────────────────

    [Fact]
    public void Predict_NegativeTarget_CannotPredictAndCountersClampToZero()
    {
        var prediction = WorkOrderDelayPredictor.Predict(NeutralInput(target: -10, ok: -5, recent: 100));

        Assert.False(prediction.CanPredict);
        Assert.Equal(0, prediction.CompletedOk);
        Assert.Equal(0, prediction.CompletedNg);
        Assert.Equal(0, prediction.RemainingQuantity);
    }

    [Fact]
    public void Predict_CompletedExceedsTarget_RemainingIsZeroAndEstimateIsNow()
    {
        var prediction = WorkOrderDelayPredictor.Predict(NeutralInput(
            target: 100, ok: 150, recent: 100, plannedEnd: Now.AddHours(1)));

        Assert.True(prediction.CanPredict);
        Assert.Equal(0, prediction.RemainingQuantity);
        Assert.Equal(0.0, prediction.RequiredTotalPieces, 6);
        Assert.Equal(Now, prediction.EstimatedCompletion);
        // Now − (Now + 1h) = −60 分钟 → 提前 60
        Assert.Equal(-60, prediction.DelayMinutes);
        Assert.False(prediction.HasDelayRisk);
    }

    [Fact]
    public void Predict_ChangeoverMinutes_ShiftsEstimateAndNegativeIsClamped()
    {
        // 600 ÷ 600 = 1 小时 + 换型 30 分钟 = 1.5 小时（二进制精确）
        var withChangeover = WorkOrderDelayPredictor.Predict(NeutralInput(
            target: 600, ok: 0, recent: 600, changeover: 30));
        Assert.Equal(Now.AddMinutes(90), withChangeover.EstimatedCompletion);
        Assert.Equal(Now.AddMinutes(90), withChangeover.EarliestCompletion);
        Assert.Equal(Now.AddMinutes(90), withChangeover.LatestCompletion);

        // 负换型 → 夹到 0
        var negative = WorkOrderDelayPredictor.Predict(NeutralInput(
            target: 600, ok: 0, recent: 600, changeover: -30));
        Assert.Equal(Now.AddHours(1), negative.EstimatedCompletion);
    }

    [Fact]
    public void Predict_NullInput_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => WorkOrderDelayPredictor.Predict(null!));
    }

    // ──────────────────────────── 历史回放 ────────────────────────────

    [Fact]
    public void Replay_CheckpointTime_TakesThreeQuartersOfRun()
    {
        var started = new DateTime(2026, 3, 10, 6, 0, 0);

        // 运行 4 小时 → checkpoint = 06:00 + 3h = 09:00
        Assert.Equal(new DateTime(2026, 3, 10, 9, 0, 0), WorkOrderDelayReplay.CheckpointTime(started, started.AddHours(4)));

        // 运行 29 分钟 < 30 → 不参与回放
        Assert.Null(WorkOrderDelayReplay.CheckpointTime(started, started.AddMinutes(29)));

        // 恰好 30 分钟 → 参与，checkpoint = +22.5 分钟（30 × 0.75，二进制精确）
        Assert.Equal(started.AddMinutes(22.5), WorkOrderDelayReplay.CheckpointTime(started, started.AddMinutes(30)));
    }

    [Fact]
    public void Replay_Evaluate_AggregatesErrorStatistics()
    {
        var actual = new DateTime(2026, 3, 10, 12, 0, 0);
        var stats = WorkOrderDelayReplay.Evaluate(
        [
            new WorkOrderDelayReplaySample(actual.AddMinutes(30), actual),   // +30 → 命中（|30| ≤ 30，含边界）
            new WorkOrderDelayReplaySample(actual.AddMinutes(-60), actual),  // −60 → 未命中
        ]);

        Assert.Equal(2, stats.Samples);
        Assert.Equal(45.0, stats.MeanAbsoluteErrorMinutes, 6);   // (30 + 60) / 2
        Assert.Equal(-15.0, stats.MeanBiasMinutes, 6);           // (30 − 60) / 2，正=偏晚
        Assert.Equal(1, stats.WithinHitWindow);
        Assert.Equal(60.0, stats.MaxAbsoluteErrorMinutes, 6);
    }

    [Fact]
    public void Replay_Evaluate_EmptySamples_ReturnsZeroStats()
    {
        var stats = WorkOrderDelayReplay.Evaluate([]);
        Assert.Equal(0, stats.Samples);
    }

    [Fact]
    public void Replay_EndToEnd_PredictAtCheckpointComparedToActualCompletion()
    {
        // 与 FactSheet 回放同口径：06:00–10:00 运行 4 小时，checkpoint 09:00 时已完成 600、速度 200
        // → 预计 11:00 完成，实际 10:00 → 误差 +60 分钟，超出 ±30 命中窗口
        var started = new DateTime(2026, 3, 10, 6, 0, 0);
        var completed = started.AddHours(4);
        var checkpoint = WorkOrderDelayReplay.CheckpointTime(started, completed)!.Value;
        Assert.Equal(started.AddHours(3), checkpoint);

        var prediction = WorkOrderDelayPredictor.Predict(new WorkOrderDelayPredictionInput
        {
            TargetQuantity = 1000,
            CompletedOk = 600,
            RecentSpeedPerHour = 200,
            Now = checkpoint,
        });
        Assert.True(prediction.CanPredict);
        Assert.Equal(started.AddHours(5), prediction.EstimatedCompletion); // 09:00 + 400 ÷ 200 = 11:00

        var stats = WorkOrderDelayReplay.Evaluate([new WorkOrderDelayReplaySample(prediction.EstimatedCompletion!.Value, completed)]);
        Assert.Equal(1, stats.Samples);
        Assert.Equal(60.0, stats.MeanAbsoluteErrorMinutes, 6);
        Assert.Equal(60.0, stats.MeanBiasMinutes, 6);
        Assert.Equal(0, stats.WithinHitWindow);
    }

    // ──────────────────────────── 辅助 ────────────────────────────

    /// <summary>中性输入：除显式指定的参数外，所有风险因素均不触发（停机 0、良率 0、状态未知、无班次）。</summary>
    private static WorkOrderDelayPredictionInput NeutralInput(
        int target = 1000,
        int ok = 0,
        double recent = 0,
        double sinceStart = 0,
        int targetCycle = 0,
        double downtime = 0,
        double quality = 0,
        double remainingShift = 0,
        double changeover = 0,
        int? statusWord = null,
        DateTime? plannedEnd = null)
        => new()
        {
            TargetQuantity = target,
            CompletedOk = ok,
            CompletedNg = 0,
            RecentSpeedPerHour = recent,
            SinceStartSpeedPerHour = sinceStart,
            TargetCycle = targetCycle,
            DowntimeRatio = downtime,
            QualityRate = quality,
            RemainingShiftSeconds = remainingShift,
            ChangeoverMinutes = changeover,
            DeviceStatusWord = statusWord,
            PlannedEnd = plannedEnd ?? default,
            Now = Now,
        };
}