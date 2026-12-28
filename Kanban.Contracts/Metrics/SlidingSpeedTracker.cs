namespace Kanban.Contracts.Metrics;

/// <summary>
/// 滑动窗口生产速度计算器（WPF 与 WASM 共用）。
/// 通过记录固定时间窗口内的 (时间戳, 总产量, 累计运行时长) 样本，
/// 计算窗口内产量增量 / 运行时长增量（件/小时），从而：
/// 1. 消除启动恢复本班次累计产量但 RunTime 从 0 累计时的百倍尖峰；
/// 2. 避免单次/前几秒出件造成的剧烈抖动；
/// 3. 报警/待机/离线期间 RunTime 与产量不变时保持上次有效速度。
/// </summary>
public sealed class SlidingSpeedTracker
{
    private readonly record struct Sample(DateTime Timestamp, int Output, double RunTime);

    /// <summary>默认滑动窗口时长（3 分钟）。</summary>
    public static readonly TimeSpan DefaultWindowDuration = TimeSpan.FromMinutes(3);

    /// <summary>默认最小运行增量阈值（15 秒），不足时返回 0 防止启动瞬间尖峰。</summary>
    public const double DefaultMinRunDeltaSeconds = 15.0;

    /// <summary>队列最大样本数上限，防止高频调用下内存无界增长。</summary>
    public const int DefaultMaxSamples = 1800;

    private readonly TimeSpan _windowDuration;
    private readonly double _minRunDeltaSeconds;
    private readonly int _maxSamples;
    private readonly Queue<Sample> _samples = new();

    private int _lastOutput;
    private double _lastRunTime;
    private double _lastSpeed;

    public SlidingSpeedTracker(
        TimeSpan? windowDuration = null,
        double minRunDeltaSeconds = DefaultMinRunDeltaSeconds,
        int maxSamples = DefaultMaxSamples)
    {
        _windowDuration = windowDuration is { TotalSeconds: > 0 } w ? w : DefaultWindowDuration;
        _minRunDeltaSeconds = minRunDeltaSeconds > 0 ? minRunDeltaSeconds : DefaultMinRunDeltaSeconds;
        _maxSamples = maxSamples >= 2 ? maxSamples : DefaultMaxSamples;
    }

    /// <summary>当前最新的滑窗速度（件/小时）。</summary>
    public double CurrentSpeed => _lastSpeed;

    /// <summary>清空窗口与缓存速度。</summary>
    public void Reset()
    {
        _samples.Clear();
        _lastOutput = 0;
        _lastRunTime = 0;
        _lastSpeed = 0;
    }

    /// <summary>
    /// 喂入一次最新采集快照并计算当前滑动窗口速度（件/小时）。
    /// </summary>
    public double Record(int totalOutput, double runTimeSeconds, DateTime? timestamp = null)
    {
        var now = timestamp ?? DateTime.Now;
        if (totalOutput < 0) totalOutput = 0;
        if (runTimeSeconds < 0) runTimeSeconds = 0;

        // 计数器回退、班次清零或 RunTime 重建回退时清空窗口重新建立基线
        if (_samples.Count > 0 && (totalOutput < _lastOutput || runTimeSeconds < _lastRunTime))
        {
            _samples.Clear();
            _lastSpeed = 0;
        }

        if (_samples.Count == 0)
        {
            _samples.Enqueue(new Sample(now, totalOutput, runTimeSeconds));
            _lastOutput = totalOutput;
            _lastRunTime = runTimeSeconds;
            _lastSpeed = 0;
            return 0;
        }

        // 设备处于报警/待机/离线且产量与运行时长均无变化时，保持上次有效速度，
        // 避免静止点挤掉窗口内的运行样本导致速度归零。
        if (totalOutput == _lastOutput && Math.Abs(runTimeSeconds - _lastRunTime) < 1e-9)
        {
            return _lastSpeed;
        }

        // 淘汰超出时间窗口或容量上限的旧样本（至少保留 1 个基准点用于求差）
        while (_samples.Count > 1 && (now - _samples.Peek().Timestamp) > _windowDuration)
        {
            _samples.Dequeue();
        }
        while (_samples.Count >= _maxSamples)
        {
            _samples.Dequeue();
        }

        _samples.Enqueue(new Sample(now, totalOutput, runTimeSeconds));
        _lastOutput = totalOutput;
        _lastRunTime = runTimeSeconds;

        var oldest = _samples.Peek();
        var runDelta = runTimeSeconds - oldest.RunTime;
        var outputDelta = totalOutput - oldest.Output;

        _lastSpeed = runDelta >= _minRunDeltaSeconds && outputDelta >= 0
            ? outputDelta / (runDelta / 3600.0)
            : 0;

        return _lastSpeed;
    }
}
