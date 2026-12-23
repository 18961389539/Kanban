using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using MainAPP.ViewModels;

namespace MainAPP.Services;

/// <summary>基线计算结果：Value + 样本数 + 是否足够建立基线。</summary>
public sealed record BaselineResult(double Value, int SampleCount, int RequiredSamples, bool IsSufficient)
{
    public static BaselineResult Insufficient(int samples, int required) => new(0, samples, required, false);

    public static BaselineResult Sufficient(double value, int samples, int required) => new(value, samples, required, true);
}

/// <summary>时间窗口内的产量与状态时长（秒）。</summary>
public sealed record RangeProductionMetrics(
    int Ok,
    int Ng,
    double RunSeconds,
    double AlarmSeconds,
    double PausedSeconds,
    double OfflineSeconds,
    double Oee)
{
    public int Total => Ok + Ng;
}

/// <summary>
/// 历史基线与实时指标计算：只读历史库，不依赖 UI/大模型。
/// 数据不足时返回 <see cref="BaselineResult.IsSufficient"/> = false，由检测引擎转换为
/// 明确的「无法建立基线」提示。
/// </summary>
public sealed class ProductionBaselineService
{
    private readonly IHistoryService _history;
    private readonly object _cacheGate = new();
    private readonly Dictionary<string, (DateTime StoredAtUtc, BaselineResult Result)> _cache = new();
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(20);

    public ProductionBaselineService(IHistoryService history)
    {
        _history = history;
    }

    /// <summary>
    /// 计算当前窗口内的实际产量（件）。无数据或只有无法确认差分的单条快照时返回 null。
    /// </summary>
    public int? TryComputeWindowProduction(string deviceId, DateTime from, DateTime to)
    {
        var logs = _history.QueryProductionLogs(from.AddHours(-2), to, deviceId);
        var inWindow = logs.Where(log => log.Timestamp >= from && log.Timestamp <= to).ToList();
        if (inWindow.Count == 0)
            return null;
        var before = logs.Where(log => log.Timestamp < from).ToList();
        if (inWindow.Count == 1 && !HasSameShiftBefore(before, inWindow[0]))
            return null;
        var (ok, ng) = HistoryQueryHelper.SumWindowProduction(inWindow, before, from);
        return ok + ng;
    }

    /// <summary>
    /// 历史同期产量基线：前 N 天同一时段窗口的产量中位数。
    /// </summary>
    public BaselineResult ComputeProductionBaseline(
        string deviceId, DateTime windowStart, DateTime windowEnd, int lookbackDays, int minSamples)
    {
        var key = $"prod|{deviceId}|{windowStart.Ticks}|{windowEnd.Ticks}|{lookbackDays}|{minSamples}";
        if (TryGetCached(key, out var cached))
            return cached;

        var samples = new List<double>();
        for (var offset = 1; offset <= lookbackDays; offset++)
        {
            var dayFrom = windowStart.AddDays(-offset);
            var dayTo = windowEnd.AddDays(-offset);
            var logs = _history.QueryProductionLogs(dayFrom.AddHours(-2), dayTo, deviceId);
            var inWindow = logs.Where(log => log.Timestamp >= dayFrom && log.Timestamp <= dayTo).ToList();
            if (inWindow.Count == 0)
                continue;
            var before = logs.Where(log => log.Timestamp < dayFrom).ToList();
            if (inWindow.Count == 1 && !HasSameShiftBefore(before, inWindow[0]))
                continue;
            var (ok, ng) = HistoryQueryHelper.SumWindowProduction(inWindow, before, dayFrom);
            samples.Add(ok + ng);
        }

        var result = Build(samples, minSamples);
        StoreCached(key, result);
        return result;
    }

    /// <summary>
    /// 历史同期节拍基线：前 N 天同一时段窗口的「运行秒数 / 产量」中位数（秒/件）。
    /// </summary>
    public BaselineResult ComputeCycleTimeBaseline(
        string deviceId, DateTime windowStart, DateTime windowEnd, int lookbackDays, int minSamples)
    {
        var key = $"cycle|{deviceId}|{windowStart.Ticks}|{windowEnd.Ticks}|{lookbackDays}|{minSamples}";
        if (TryGetCached(key, out var cached))
            return cached;

        var samples = new List<double>();
        for (var offset = 1; offset <= lookbackDays; offset++)
        {
            var metrics = ComputeRangeMetrics(deviceId, windowStart.AddDays(-offset), windowEnd.AddDays(-offset), targetCycle: 0);
            if (metrics.Total > 0 && metrics.RunSeconds > 0)
                samples.Add(metrics.RunSeconds / metrics.Total);
        }

        var result = Build(samples, minSamples);
        StoreCached(key, result);
        return result;
    }

    /// <summary>
    /// 历史同班次 OEE 基线：前 N 天同一班次区间的 OEE 中位数（0..1）。
    /// </summary>
    public BaselineResult ComputeOeeBaseline(
        string deviceId, DateTime shiftStart, DateTime shiftEnd, int targetCycle, int lookbackDays, int minSamples)
    {
        var key = $"oee|{deviceId}|{shiftStart.Ticks}|{shiftEnd.Ticks}|{targetCycle}|{lookbackDays}|{minSamples}";
        if (TryGetCached(key, out var cached))
            return cached;

        var samples = new List<double>();
        if (targetCycle > 0)
        {
            for (var offset = 1; offset <= lookbackDays; offset++)
            {
                var metrics = ComputeRangeMetrics(deviceId, shiftStart.AddDays(-offset), shiftEnd.AddDays(-offset), targetCycle);
                if (metrics.Total > 0 && metrics.RunSeconds > 0)
                    samples.Add(metrics.Oee);
            }
        }

        var result = Build(samples, minSamples);
        StoreCached(key, result);
        return result;
    }

    /// <summary>
    /// 历史同班次良率基线：前 N 天同一班次区间内、样本量达标的良率（百分比）中位数。
    /// </summary>
    public BaselineResult ComputeYieldBaseline(
        string deviceId, DateTime shiftStart, DateTime shiftEnd, int minSampleSize, int lookbackDays, int minSamples)
    {
        var key = $"yield|{deviceId}|{shiftStart.Ticks}|{shiftEnd.Ticks}|{minSampleSize}|{lookbackDays}|{minSamples}";
        if (TryGetCached(key, out var cached))
            return cached;

        var samples = new List<double>();
        for (var offset = 1; offset <= lookbackDays; offset++)
        {
            var metrics = ComputeRangeMetrics(deviceId, shiftStart.AddDays(-offset), shiftEnd.AddDays(-offset), targetCycle: 0);
            if (metrics.Total >= minSampleSize && metrics.Total > 0)
                samples.Add(metrics.Ok * 100.0 / metrics.Total);
        }

        var result = Build(samples, minSamples);
        StoreCached(key, result);
        return result;
    }

    /// <summary>
    /// 历史同期微停机基线：前 N 天同一时段窗口内的短停机次数中位数。
    /// 只有存在状态转换数据的历史窗口才计入样本。
    /// </summary>
    public BaselineResult ComputeMicroStopBaseline(
        string deviceId, DateTime windowStart, DateTime windowEnd, int maxSeconds, int lookbackDays, int minSamples)
    {
        var key = $"micro|{deviceId}|{windowStart.Ticks}|{windowEnd.Ticks}|{maxSeconds}|{lookbackDays}|{minSamples}";
        if (TryGetCached(key, out var cached))
            return cached;

        var samples = new List<double>();
        for (var offset = 1; offset <= lookbackDays; offset++)
        {
            var dayFrom = windowStart.AddDays(-offset);
            var dayTo = windowEnd.AddDays(-offset);
            var transitions = _history.QueryStatusTransitions(deviceId, dayFrom, dayTo);
            if (transitions.Count == 0)
                continue;
            var initial = _history.GetLatestStatusBefore(deviceId, dayFrom)?.CurrentState ?? (int)DeviceStatus.Offline;
            samples.Add(CountMicroStops(transitions, initial, dayFrom, dayTo, maxSeconds));
        }

        var result = Build(samples, minSamples);
        StoreCached(key, result);
        return result;
    }

    /// <summary>
    /// 计算区间产量、各状态时长与 OEE。目标节拍 &lt;= 0 时 OEE 返回 0（不虚构性能率）。
    /// </summary>
    public RangeProductionMetrics ComputeRangeMetrics(string deviceId, DateTime from, DateTime to, int targetCycle)
    {
        var logs = _history.QueryProductionLogs(from.AddHours(-2), to, deviceId);
        var inWindow = logs.Where(log => log.Timestamp >= from && log.Timestamp <= to).ToList();
        var before = logs.Where(log => log.Timestamp < from).ToList();
        int ok = 0, ng = 0;
        if (inWindow.Count > 0)
        {
            (ok, ng) = HistoryQueryHelper.SumWindowProduction(inWindow, before, from);
            if (inWindow.Count == 1 && !HasSameShiftBefore(before, inWindow[0]))
            {
                ok = Math.Max(0, inWindow[0].OkProduction);
                ng = Math.Max(0, inWindow[0].NgProduction);
            }
        }

        var transitions = _history.QueryStatusTransitions(deviceId, from, to);
        var initial = _history.GetLatestStatusBefore(deviceId, from)?.CurrentState ?? (int)DeviceStatus.Offline;
        var durations = OeeCalculator.CalculateStateDurations(transitions, from, to, initial);
        var quality = OeeCalculator.CalculateQualityRate(ok, ng);
        var performance = targetCycle > 0
            ? OeeCalculator.CalculatePerformanceRate(ok, ng, targetCycle, durations.RunTime)
            : 0;
        var availability = OeeCalculator.CalculateAvailabilityRate(durations.RunTime, durations.AlarmTime);
        var oee = targetCycle > 0 ? OeeCalculator.CalculateOee(quality, performance, availability) : 0;
        return new RangeProductionMetrics(ok, ng, durations.RunTime, durations.AlarmTime, durations.PausedTime, durations.OfflineTime, oee);
    }

    /// <summary>统计区间内已完成的短停机次数（非运行状态持续不超过 maxSeconds）。</summary>
    public int CountMicroStops(string deviceId, DateTime from, DateTime to, int maxSeconds)
    {
        var transitions = _history.QueryStatusTransitions(deviceId, from, to);
        if (transitions.Count == 0)
            return 0;
        var initial = _history.GetLatestStatusBefore(deviceId, from)?.CurrentState ?? (int)DeviceStatus.Offline;
        return CountMicroStops(transitions, initial, from, to, maxSeconds);
    }

    /// <summary>
    /// 短停机聚合：只统计在窗口内「运行 → 非运行 → 运行」且持续时长不超过阈值的完整片段，
    /// 不把窗口开始前已经发生的长时间停机误算为微停机。
    /// </summary>
    public static int CountMicroStops(
        IReadOnlyList<StatusTransitionRecord> transitions,
        int initialState,
        DateTime from,
        DateTime to,
        int maxSeconds)
    {
        var count = 0;
        var current = initialState;
        DateTime? stopStart = null;
        foreach (var transition in transitions.OrderBy(item => item.EventTime))
        {
            if (transition.EventTime < from || transition.EventTime > to)
                continue;
            var next = transition.CurrentState;
            if (current == (int)DeviceStatus.Running && next != (int)DeviceStatus.Running)
            {
                stopStart = transition.EventTime;
            }
            else if (current != (int)DeviceStatus.Running && next == (int)DeviceStatus.Running)
            {
                if (stopStart.HasValue)
                {
                    var duration = (transition.EventTime - stopStart.Value).TotalSeconds;
                    if (duration > 0 && duration <= maxSeconds)
                        count++;
                }
                stopStart = null;
            }
            current = next;
        }
        return count;
    }

    private static bool HasSameShiftBefore(List<ProductionLog> before, ProductionLog log)
        => before.Any(item => string.Equals(item.ShiftName, log.ShiftName, StringComparison.Ordinal));

    private static BaselineResult Build(List<double> samples, int minSamples)
    {
        var required = Math.Max(1, minSamples);
        if (samples.Count < required)
            return BaselineResult.Insufficient(samples.Count, required);
        return BaselineResult.Sufficient(Median(samples), samples.Count, required);
    }

    private static double Median(List<double> values)
    {
        var ordered = values.OrderBy(value => value).ToList();
        var middle = ordered.Count / 2;
        return ordered.Count % 2 == 1
            ? ordered[middle]
            : (ordered[middle - 1] + ordered[middle]) / 2.0;
    }

    private bool TryGetCached(string key, out BaselineResult result)
    {
        lock (_cacheGate)
        {
            if (_cache.TryGetValue(key, out var entry) && DateTime.UtcNow - entry.StoredAtUtc < CacheTtl)
            {
                result = entry.Result;
                return true;
            }
        }
        result = null!;
        return false;
    }

    private void StoreCached(string key, BaselineResult result)
    {
        lock (_cacheGate)
        {
            _cache[key] = (DateTime.UtcNow, result);
        }
    }
}
