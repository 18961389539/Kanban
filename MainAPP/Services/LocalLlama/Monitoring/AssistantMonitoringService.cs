using System.Threading.Channels;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Services;
using Serilog;

namespace MainAPP.Services;

/// <summary>
/// AI 主动异常监测服务：后台定时执行本地规则检测（无需打开 AI 对话窗口），
/// 确认异常后经去重、严重度评估、可选的大模型解释，再通过通知服务主动提醒。
/// 运行在独立后台任务中，只读历史库与设备快照，不参与 PLC 采集轮询线程。
/// </summary>
public sealed class AssistantMonitoringService : IDisposable
{
    private const int MaxRecentEvents = 100;

    private readonly AppSettings _settings;
    private readonly DeviceRepository _devices;
    private readonly AnomalyDetectionEngine _engine;
    private readonly AnomalyDeduplicator _deduplicator;
    private readonly AnomalyNotificationService _notifications;
    private readonly object _lifecycleLock = new();
    private readonly object _eventsLock = new();
    private readonly List<AnomalyEvent> _recentEvents = [];
    private readonly Dictionary<string, BaselineNotice> _notices = new(StringComparer.Ordinal);
    private readonly Channel<AnomalyEvent> _explainQueue = Channel.CreateBounded<AnomalyEvent>(
        new BoundedChannelOptions(50)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
    private CancellationTokenSource? _cancellation;
    private CancellationTokenSource? _explainCancellation;
    private Task? _worker;
    private Task? _explainWorker;
    private int _pendingExplanations;
    private int _disposed;

    public AssistantMonitoringService(
        AppSettings settings,
        DeviceRepository devices,
        AnomalyDetectionEngine engine,
        AnomalyDeduplicator deduplicator,
        AnomalyNotificationService notifications)
    {
        _settings = settings;
        _devices = devices;
        _engine = engine;
        _deduplicator = deduplicator;
        _notifications = notifications;
        Settings = AnomalyMonitoringSettings.Load(settings);
    }

    /// <summary>当前主动监测配置（阈值、排除规则、按设备/产品/班次覆盖）。</summary>
    public AnomalyMonitoringSettings Settings { get; }

    /// <summary>是否已启用（用户设置开关）。关闭后后台循环空转，不产生提醒。</summary>
    public bool IsEnabled => _settings.EnableProactiveMonitoring;

    public bool IsRunning
    {
        get
        {
            lock (_lifecycleLock)
                return _worker is not null;
        }
    }

    /// <summary>新的异常提醒已生成（后台线程触发）。</summary>
    public event Action<AnomalyEvent>? EventDetected;

    /// <summary>已有异常补充了大模型解释后触发（后台线程触发）。</summary>
    public event Action<AnomalyEvent>? EventUpdated;

    /// <summary>最近事件或基线提示发生变化。</summary>
    public event Action? EventsChanged;

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (_worker is not null)
                return;
            _cancellation = new CancellationTokenSource();
            _worker = Task.Run(() => RunAsync(_cancellation.Token));
        }
    }

    public async Task StopAsync()
    {
        Task? worker;
        Task? explainWorker;
        lock (_lifecycleLock)
        {
            worker = _worker;
            _worker = null;
            _cancellation?.Cancel();

            explainWorker = _explainWorker;
            _explainWorker = null;
            _explainCancellation?.Cancel();
        }

        _explainQueue.Writer.TryComplete();

        if (worker is not null)
        {
            try
            {
                await worker.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (TimeoutException)
            {
                Log.Warning("Proactive monitoring service stop timed out");
            }
        }

        if (explainWorker is not null)
        {
            try
            {
                await explainWorker.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (TimeoutException)
            {
                Log.Warning("Proactive monitoring explanation worker stop timed out");
            }
        }

        lock (_lifecycleLock)
        {
            _cancellation?.Dispose();
            _cancellation = null;
            _explainCancellation?.Dispose();
            _explainCancellation = null;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        StopAsync().GetAwaiter().GetResult();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RunOnceAsync(DateTime.Now, cancellationToken).ConfigureAwait(false);
            var intervalSeconds = Math.Clamp(Settings.Thresholds.DetectionIntervalSeconds, 5, 60);
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(intervalSeconds));
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await RunOnceAsync(DateTime.Now, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Proactive monitoring service stopped unexpectedly");
        }
    }

    /// <summary>
    /// 执行一轮检测（供后台循环与单元测试调用）。关闭主动监测时直接返回。
    /// </summary>
    internal async Task RunOnceAsync(DateTime now, CancellationToken cancellationToken = default)
    {
        if (!_settings.EnableProactiveMonitoring)
            return;

        var devices = _devices.GetDevicesSnapshot();
        var runtimeMap = _devices.RuntimeMap;
        foreach (var device in devices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                runtimeMap.TryGetValue(device.Id, out var runtime);
                var evaluation = _engine.Evaluate(device, runtime, now, Settings, cancellationToken);
                UpdateNotices(device.Id, evaluation.BaselineNotices);

                foreach (var candidate in evaluation.Events)
                {
                    var suppression = TimeSpan.FromMinutes(Math.Max(1, Settings.Thresholds.DedupeWindowMinutes));
                    if (!_deduplicator.ShouldNotify(candidate, now, suppression))
                        continue;

                    // 规则命中后立即发布本地规则提醒，不等待大模型解释，避免超时拖慢基础监测。
                    var immediate = _notifications.WithRuleFallback(candidate);
                    AddEvent(immediate);
                    _notifications.Publish(immediate);
                    try
                    {
                        EventDetected?.Invoke(immediate);
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "Monitoring event subscriber failed for {Device}", device.Name);
                    }

                    EnqueueExplanation(immediate);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Monitoring evaluation failed for {Device}", device.Name);
            }
        }
    }

    /// <summary>最近生成的异常提醒（最新在前）。</summary>
    public IReadOnlyList<AnomalyEvent> GetRecentEvents(int max = 20)
    {
        lock (_eventsLock)
        {
            return _recentEvents.Take(Math.Max(1, max)).ToList();
        }
    }

    /// <summary>最近一轮检测中数据量不足、无法建立基线的提示。</summary>
    public IReadOnlyList<BaselineNotice> GetBaselineNotices()
    {
        lock (_eventsLock)
        {
            return _notices.Values.ToList();
        }
    }

    /// <summary>暂时忽略某条提醒（在配置的忽略时长内不再提醒）。</summary>
    public void Ignore(string eventId, DateTime? now = null)
    {
        AnomalyEvent? target = null;
        lock (_eventsLock)
        {
            var index = _recentEvents.FindIndex(item => item.Id == eventId);
            if (index >= 0)
            {
                target = _recentEvents[index] with { IsIgnored = true };
                _recentEvents[index] = target;
            }
        }
        if (target is null)
            return;
        _deduplicator.Ignore(
            target,
            now ?? DateTime.Now,
            TimeSpan.FromMinutes(Math.Max(1, Settings.Thresholds.IgnoreMinutes)));
        EventsChanged?.Invoke();
    }

    /// <summary>暂时忽略某条提醒（UI 直接持有事件对象时使用）。</summary>
    public void Ignore(AnomalyEvent evt, DateTime? now = null)
    {
        _deduplicator.Ignore(
            evt,
            now ?? DateTime.Now,
            TimeSpan.FromMinutes(Math.Max(1, Settings.Thresholds.IgnoreMinutes)));
        Ignore(evt.Id, now);
    }

    private void AddEvent(AnomalyEvent evt)
    {
        lock (_eventsLock)
        {
            _recentEvents.Insert(0, evt);
            if (_recentEvents.Count > MaxRecentEvents)
                _recentEvents.RemoveRange(MaxRecentEvents, _recentEvents.Count - MaxRecentEvents);
        }
        EventsChanged?.Invoke();
    }

    private void UpdateEvent(AnomalyEvent enriched)
    {
        var updated = false;
        lock (_eventsLock)
        {
            var index = _recentEvents.FindIndex(item => string.Equals(item.Id, enriched.Id, StringComparison.Ordinal));
            if (index >= 0)
            {
                var existing = _recentEvents[index];
                _recentEvents[index] = enriched with { IsIgnored = existing.IsIgnored };
                updated = true;
            }
        }
        if (!updated)
            return;
        EventsChanged?.Invoke();
        try
        {
            EventUpdated?.Invoke(enriched);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Monitoring event update subscriber failed for {Device}", enriched.DeviceName);
        }
    }

    private void EnqueueExplanation(AnomalyEvent evt)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;
        EnsureExplanationWorkerStarted();
        Interlocked.Increment(ref _pendingExplanations);
        if (!_explainQueue.Writer.TryWrite(evt))
            Interlocked.Decrement(ref _pendingExplanations);
    }

    private void EnsureExplanationWorkerStarted()
    {
        lock (_lifecycleLock)
        {
            if (_explainWorker is not null || Volatile.Read(ref _disposed) != 0)
                return;
            _explainCancellation = new CancellationTokenSource();
            var token = _explainCancellation.Token;
            _explainWorker = Task.Run(() => ProcessExplanationQueueAsync(token), token);
        }
    }

    private async Task ProcessExplanationQueueAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var evt in _explainQueue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    var enriched = await _notifications.ExplainAsync(evt, cancellationToken).ConfigureAwait(false);
                    if (enriched.UsedLlm)
                        UpdateEvent(enriched);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Background anomaly explanation failed for {Device}", evt.DeviceName);
                }
                finally
                {
                    Interlocked.Decrement(ref _pendingExplanations);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>等待后台解释队列清空（供单元测试确定性验证异步解释结果）。</summary>
    internal async Task WaitForExplanationQueueAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (Volatile.Read(ref _pendingExplanations) > 0 && DateTime.UtcNow < deadline)
            await Task.Delay(15).ConfigureAwait(false);
    }

    private void UpdateNotices(string deviceId, IReadOnlyList<BaselineNotice> notices)
    {
        var prefix = deviceId + "|";
        lock (_eventsLock)
        {
            var staleKeys = _notices.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToList();
            foreach (var key in staleKeys)
                _notices.Remove(key);
            foreach (var notice in notices)
                _notices[$"{prefix}{(int)notice.Rule}"] = notice;
        }
        EventsChanged?.Invoke();
    }
}
