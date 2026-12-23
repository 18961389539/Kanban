namespace Kanban.Contracts.Metrics;

/// <summary>
/// 延期预测所用速度的来源。按可信度从高到低：最近窗口观测 &gt; 开工以来平均 &gt; 额定目标产能。
/// </summary>
public enum WorkOrderSpeedSource
{
    /// <summary>没有任何可用速度，无法预测。</summary>
    None = 0,

    /// <summary>最近窗口（如最近 30 分钟）的实际观测速度，最贴近当前节奏。</summary>
    RecentWindow = 1,

    /// <summary>开工以来的平均速度，窗口较长、对近期变化不敏感。</summary>
    SinceStart = 2,

    /// <summary>设备额定目标产能，纯理论值、无实际观测佐证。</summary>
    TargetCycle = 3,
}

/// <summary>
/// 延期风险因素位标记。由 <see cref="WorkOrderDelayPredictor.Predict"/> 按阈值判定，
/// 供上层（FactSheet/看板）组织成"主要影响因素"文案。
/// </summary>
[Flags]
public enum WorkOrderDelayFactor
{
    None = 0,

    /// <summary>当前有效速度低于额定目标产能的 <see cref="WorkOrderDelayPredictor.SpeedBelowTargetRatio"/> 倍。</summary>
    SpeedBelowTarget = 1,

    /// <summary>历史停机比例不低于 <see cref="WorkOrderDelayPredictor.HighDowntimeRatio"/>。</summary>
    HighDowntime = 2,

    /// <summary>当前良率低于 <see cref="QualityThresholds.Warning"/>。</summary>
    LowQuality = 4,

    /// <summary>设备当前状态不是运行（报警/待机/离线）。</summary>
    DeviceNotRunning = 8,

    /// <summary>预计完成时间超出本班剩余有效工作时间。</summary>
    ShiftTimeInsufficient = 16,
}

/// <summary>预测可信度。速度来源越贴近当前实际观测，可信度越高。</summary>
public enum WorkOrderPredictionConfidence
{
    Low = 0,
    Medium = 1,
    High = 2,
}

/// <summary>
/// 工单延期预测的输入。所有数值由调用方（采集/历史链路）按统一口径算好后传入，
/// 预测器本身只做纯计算、不访问数据库或设备。
/// </summary>
public sealed class WorkOrderDelayPredictionInput
{
    /// <summary>工单计划数量（件）。&lt;=0 时无法预测。</summary>
    public int TargetQuantity { get; init; }

    /// <summary>已完成合格数量（件）。</summary>
    public int CompletedOk { get; init; }

    /// <summary>已完成不良数量（件）。</summary>
    public int CompletedNg { get; init; }

    /// <summary>最近窗口实际生产速度（件/小时，合格+不良合计吞吐）。&lt;=0 表示该源不可用。</summary>
    public double RecentSpeedPerHour { get; init; }

    /// <summary>开工以来平均生产速度（件/小时）。&lt;=0 表示该源不可用。</summary>
    public double SinceStartSpeedPerHour { get; init; }

    /// <summary>设备额定目标产能（件/小时）。&lt;=0 表示未设。</summary>
    public int TargetCycle { get; init; }

    /// <summary>历史停机比例（0~1，停机时长 ÷ 总时长）。</summary>
    public double DowntimeRatio { get; init; }

    /// <summary>当前良率（0~1）。&lt;=0 表示无质量数据，预测器按 1.0 处理。</summary>
    public double QualityRate { get; init; }

    /// <summary>本班剩余有效工作时间（秒）。&lt;=0 表示未知，不做班次时间判定。</summary>
    public double RemainingShiftSeconds { get; init; }

    /// <summary>预计换型时间（分钟）。当前系统未建模换型，默认 0。</summary>
    public double ChangeoverMinutes { get; init; }

    /// <summary>当前设备状态字（0=离线 1=运行 2=报警 3=待机）。null 表示未知。</summary>
    public int? DeviceStatusWord { get; init; }

    /// <summary>工单计划完成时间。default 表示未设，不计算延期分钟。</summary>
    public DateTime PlannedEnd { get; init; }

    /// <summary>预测基准时刻（直播用 now，历史回放用 checkpoint）。</summary>
    public DateTime Now { get; init; }
}

/// <summary>
/// 工单延期预测结果。点估计 + 区间 + 延期分钟 + 风险因素，供上层组织文案。
/// </summary>
public sealed class WorkOrderDelayPrediction
{
    /// <summary>能否给出预测（有可用速度且计划数量 &gt; 0）。</summary>
    public bool CanPredict { get; init; }

    /// <summary>已完成合格数量（件）。输入回显（夹到 &ge;0），供上层组织文案。</summary>
    public int CompletedOk { get; init; }

    /// <summary>已完成不良数量（件）。输入回显（夹到 &ge;0），供上层组织文案。</summary>
    public int CompletedNg { get; init; }

    /// <summary>剩余合格数量（件）= max(0, 计划 − 已完成合格)。</summary>
    public int RemainingQuantity { get; init; }

    /// <summary>为得到剩余合格品需投产的总件数（含预期不良）= 剩余 ÷ 良率。</summary>
    public double RequiredTotalPieces { get; init; }

    /// <summary>采用的有效速度（件/小时）。</summary>
    public double EffectiveSpeedPerHour { get; init; }

    /// <summary>有效速度的来源。</summary>
    public WorkOrderSpeedSource SpeedSource { get; init; }

    /// <summary>预测可信度。</summary>
    public WorkOrderPredictionConfidence Confidence { get; init; }

    /// <summary>预计完成时间（点估计）。无法预测时为 null。</summary>
    public DateTime? EstimatedCompletion { get; init; }

    /// <summary>区间下界（乐观）：按观测到的最好速度（含额定产能上界）推算。</summary>
    public DateTime? EarliestCompletion { get; init; }

    /// <summary>区间上界（悲观）：按观测到的最慢速度推算。</summary>
    public DateTime? LatestCompletion { get; init; }

    /// <summary>预计延期分钟（预计完成 − 计划完成，四舍五入）。未设计划或无法预测时为 null；负值表示提前。</summary>
    public int? DelayMinutes { get; init; }

    /// <summary>是否存在延期风险（预计延期 &gt; 0）。</summary>
    public bool HasDelayRisk { get; init; }

    /// <summary>触发的风险因素集合。</summary>
    public WorkOrderDelayFactor Factors { get; init; }
}

/// <summary>
/// 工单延期预测器（纯函数）。
/// 口径说明：
/// <list type="bullet">
/// <item>速度用"墙钟时间"口径——停机自然包含在观测窗口内，停机比例只作风险因素与展示，不再乘性调整速度，避免重复计算。</item>
/// <item>良率折算：剩余合格品 ÷ 良率 = 需投产总件数；与"剩余 ÷ 合格速度"数学等价。</item>
/// <item>区间不造假：取观测速度的最好/最慢（额定产能仅作乐观上界），无多源数据时区间收敛而非编造百分比。</item>
/// </list>
/// </summary>
public static class WorkOrderDelayPredictor
{
    /// <summary>有效速度低于额定产能该比例时，标记"速度低于目标"。</summary>
    public const double SpeedBelowTargetRatio = 0.8;

    /// <summary>停机比例不低于该值时，标记"停机比例高"。</summary>
    public const double HighDowntimeRatio = 0.2;

    /// <summary>良率折算下限，避免除零导致需投产件数爆炸。</summary>
    private const double MinQuality = 0.01;

    /// <summary>
    /// 按输入预测工单完成时间与延期风险。所有计算均为纯函数，不产生任何显示文案。
    /// </summary>
    public static WorkOrderDelayPrediction Predict(WorkOrderDelayPredictionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var now = input.Now;
        var target = Math.Max(0, input.TargetQuantity);
        var completedOk = Math.Max(0, input.CompletedOk);
        var remaining = Math.Max(0, target - completedOk);

        // 良率：无质量数据（<=0）按 1.0；有数据则夹到 [MinQuality, 1]。
        var quality = input.QualityRate > 0 ? Math.Clamp(input.QualityRate, MinQuality, 1.0) : 1.0;
        var requiredTotal = remaining / quality;

        // 速度链：最近窗口 → 开工以来 → 额定目标。
        double speed;
        WorkOrderSpeedSource source;
        if (input.RecentSpeedPerHour > 0)
        {
            speed = input.RecentSpeedPerHour;
            source = WorkOrderSpeedSource.RecentWindow;
        }
        else if (input.SinceStartSpeedPerHour > 0)
        {
            speed = input.SinceStartSpeedPerHour;
            source = WorkOrderSpeedSource.SinceStart;
        }
        else if (input.TargetCycle > 0)
        {
            speed = input.TargetCycle;
            source = WorkOrderSpeedSource.TargetCycle;
        }
        else
        {
            speed = 0;
            source = WorkOrderSpeedSource.None;
        }

        var canPredict = speed > 0 && target > 0;
        var confidence = source switch
        {
            WorkOrderSpeedSource.RecentWindow => WorkOrderPredictionConfidence.High,
            WorkOrderSpeedSource.SinceStart => WorkOrderPredictionConfidence.Medium,
            _ => WorkOrderPredictionConfidence.Low,
        };

        if (!canPredict)
        {
            return new WorkOrderDelayPrediction
            {
                CanPredict = false,
                CompletedOk = completedOk,
                CompletedNg = Math.Max(0, input.CompletedNg),
                RemainingQuantity = remaining,
                RequiredTotalPieces = requiredTotal,
                EffectiveSpeedPerHour = 0,
                SpeedSource = WorkOrderSpeedSource.None,
                Confidence = WorkOrderPredictionConfidence.Low,
                EstimatedCompletion = null,
                EarliestCompletion = null,
                LatestCompletion = null,
                DelayMinutes = null,
                HasDelayRisk = false,
                Factors = WorkOrderDelayFactor.None,
            };
        }

        var changeoverHours = Math.Max(0, input.ChangeoverMinutes) / 60.0;
        var estimated = now.AddHours(requiredTotal / speed + changeoverHours);

        // 区间：观测速度的最好/最慢；额定产能仅作乐观上界；无观测则收敛于采用速度。
        var observed = new List<double>();
        if (input.RecentSpeedPerHour > 0)
            observed.Add(input.RecentSpeedPerHour);
        if (input.SinceStartSpeedPerHour > 0)
            observed.Add(input.SinceStartSpeedPerHour);

        double best;
        double worst;
        if (observed.Count > 0)
        {
            best = observed.Max();
            worst = observed.Min();
            if (input.TargetCycle > 0)
                best = Math.Max(best, input.TargetCycle);
        }
        else
        {
            best = speed;
            worst = speed;
        }

        if (best < worst)
            best = worst;

        var earliest = now.AddHours(requiredTotal / best + changeoverHours);
        var latest = now.AddHours(requiredTotal / worst + changeoverHours);

        // 延期分钟：预计完成 − 计划完成；未设计划时间为 null。
        int? delayMinutes = null;
        if (input.PlannedEnd != default)
            delayMinutes = (int)Math.Round((estimated - input.PlannedEnd).TotalMinutes, MidpointRounding.AwayFromZero);

        var hasDelayRisk = delayMinutes is int delay && delay > 0;

        // 风险因素。
        var factors = WorkOrderDelayFactor.None;
        if (input.TargetCycle > 0 && speed < input.TargetCycle * SpeedBelowTargetRatio)
            factors |= WorkOrderDelayFactor.SpeedBelowTarget;
        if (input.DowntimeRatio >= HighDowntimeRatio)
            factors |= WorkOrderDelayFactor.HighDowntime;
        if (input.QualityRate > 0 && input.QualityRate < QualityThresholds.Warning)
            factors |= WorkOrderDelayFactor.LowQuality;
        if (input.DeviceStatusWord is int statusWord && statusWord != (int)Enums.DeviceStatus.Running)
            factors |= WorkOrderDelayFactor.DeviceNotRunning;
        if (input.RemainingShiftSeconds > 0 && estimated > now.AddSeconds(input.RemainingShiftSeconds))
            factors |= WorkOrderDelayFactor.ShiftTimeInsufficient;

        return new WorkOrderDelayPrediction
        {
            CanPredict = true,
            CompletedOk = completedOk,
            CompletedNg = Math.Max(0, input.CompletedNg),
            RemainingQuantity = remaining,
            RequiredTotalPieces = requiredTotal,
            EffectiveSpeedPerHour = speed,
            SpeedSource = source,
            Confidence = confidence,
            EstimatedCompletion = estimated,
            EarliestCompletion = earliest,
            LatestCompletion = latest,
            DelayMinutes = delayMinutes,
            HasDelayRisk = hasDelayRisk,
            Factors = factors,
        };
    }
}

/// <summary>
/// 历史回放样本：在某个 checkpoint 时刻用预测器算出的预计完成时间，对比工单实际完成时间。
/// </summary>
/// <param name="EstimatedCompletion">checkpoint 时刻的预测完成时间。</param>
/// <param name="ActualCompletion">工单实际完成时间。</param>
public readonly record struct WorkOrderDelayReplaySample(DateTime EstimatedCompletion, DateTime ActualCompletion);

/// <summary>历史回放统计：评估预测误差。</summary>
public sealed class WorkOrderDelayReplayStats
{
    /// <summary>参与回放的样本数。</summary>
    public int Samples { get; init; }

    /// <summary>平均绝对误差（分钟）。</summary>
    public double MeanAbsoluteErrorMinutes { get; init; }

    /// <summary>平均偏差（分钟，带符号；正=预测偏晚，负=预测偏早）。</summary>
    public double MeanBiasMinutes { get; init; }

    /// <summary>落在命中窗口（<see cref="WorkOrderDelayReplay.HitWindowMinutes"/> 分钟）内的样本数。</summary>
    public int WithinHitWindow { get; init; }

    /// <summary>最大绝对误差（分钟）。</summary>
    public double MaxAbsoluteErrorMinutes { get; init; }
}

/// <summary>
/// 历史工单回放：用已結束工单在运行中途（checkpoint）的预测对比实际完成时间，评估预测误差。
/// 只做纯计算，样本的构造（取哪些工单、checkpoint 时刻的速度/状态）由调用方负责。
/// </summary>
public static class WorkOrderDelayReplay
{
    /// <summary>checkpoint 取运行时长该比例的时刻（运行 75% 时重跑预测）。</summary>
    public const double CheckpointFraction = 0.75;

    /// <summary>运行时长低于该分钟数的工单不参与回放（样本太短、预测无意义）。</summary>
    public const double MinRunMinutes = 30;

    /// <summary>命中窗口：预测误差绝对值不超过该分钟数算命中。</summary>
    public const double HitWindowMinutes = 30;

    /// <summary>
    /// 计算回放 checkpoint 时刻 = 开始时间 + 运行时长 × <see cref="CheckpointFraction"/>。
    /// 运行时长不足 <see cref="MinRunMinutes"/> 分钟时返回 null（不参与回放）。
    /// </summary>
    public static DateTime? CheckpointTime(DateTime startedAt, DateTime completedAt)
    {
        var span = completedAt - startedAt;
        if (span.TotalMinutes < MinRunMinutes)
            return null;
        return startedAt + TimeSpan.FromTicks((long)(span.Ticks * CheckpointFraction));
    }

    /// <summary>
    /// 汇总回放样本的预测误差。空样本返回 <see cref="WorkOrderDelayReplayStats.Samples"/> 为 0 的统计。
    /// </summary>
    public static WorkOrderDelayReplayStats Evaluate(IEnumerable<WorkOrderDelayReplaySample> samples)
    {
        var list = samples as IReadOnlyList<WorkOrderDelayReplaySample> ?? samples?.ToList() ?? [];
        if (list.Count == 0)
            return new WorkOrderDelayReplayStats { Samples = 0 };

        var errors = list.Select(sample => (sample.EstimatedCompletion - sample.ActualCompletion).TotalMinutes).ToList();
        var absolute = errors.Select(Math.Abs).ToList();
        return new WorkOrderDelayReplayStats
        {
            Samples = list.Count,
            MeanAbsoluteErrorMinutes = absolute.Average(),
            MeanBiasMinutes = errors.Average(),
            WithinHitWindow = absolute.Count(error => error <= HitWindowMinutes),
            MaxAbsoluteErrorMinutes = absolute.Max(),
        };
    }
}