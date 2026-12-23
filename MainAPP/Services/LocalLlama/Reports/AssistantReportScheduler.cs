using Kanban.Collector.Core.Services;
using Serilog;

namespace MainAPP.Services;

/// <summary>
/// 交接班报告后台调度器（P0-06）：
/// 启动时立即补生成遗漏报告（软件重启恢复），之后每分钟检查新结束的班次，
/// 并在班次全部结束后汇总日报、周报。所有写入经仓储按 Key 幂等，每班仅一份正式报告。
/// </summary>
public sealed class AssistantReportScheduler : IDisposable
{
    /// <summary>重启补生成与常规检查的回溯天数。</summary>
    public const int DefaultLookbackDays = 7;
    /// <summary>班次结束超过该时长才生成视为「补生成」。</summary>
    public static readonly TimeSpan BackfillGrace = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(1);

    private readonly AppSettings _settings;
    private readonly AssistantShiftReportService _shiftService;
    private readonly AssistantDailyReportService _dailyService;
    private readonly AssistantWeeklyReportService _weeklyService;
    private readonly AssistantReportRepository _repository;
    private readonly object _lifecycleLock = new();
    private CancellationTokenSource? _cancellation;
    private Task? _worker;
    private int _disposed;

    public AssistantReportScheduler(
        AppSettings settings,
        AssistantShiftReportService shiftService,
        AssistantDailyReportService dailyService,
        AssistantWeeklyReportService weeklyService,
        AssistantReportRepository repository)
    {
        _settings = settings;
        _shiftService = shiftService;
        _dailyService = dailyService;
        _weeklyService = weeklyService;
        _repository = repository;
    }

    public bool IsEnabled => _settings.EnableAssistantShiftReport;

    public bool IsRunning
    {
        get
        {
            lock (_lifecycleLock)
                return _worker is not null;
        }
    }

    /// <summary>新报告生成（后台线程触发），供界面刷新。</summary>
    public event Action<AssistantShiftReport>? ReportGenerated;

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
        lock (_lifecycleLock)
        {
            worker = _worker;
            _worker = null;
            _cancellation?.Cancel();
        }
        if (worker is not null)
        {
            try { await worker.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (TimeoutException) { Log.Warning("交接班报告调度器停止超时"); }
        }
        lock (_lifecycleLock)
        {
            _cancellation?.Dispose();
            _cancellation = null;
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
            using var timer = new PeriodicTimer(TickInterval);
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                await RunOnceAsync(DateTime.Now, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Log.Error(ex, "交接班报告调度器异常退出");
        }
    }

    /// <summary>执行一轮检查与补生成（供后台循环与单元测试调用）。</summary>
    internal async Task RunOnceAsync(DateTime now, CancellationToken cancellationToken = default)
    {
        if (!_settings.EnableAssistantShiftReport)
            return;

        var shifts = _shiftService.GetCompletedShifts(now, DefaultLookbackDays);
        foreach (var instance in shifts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_repository.HasOfficial(instance.Key))
                continue;
            try
            {
                var report = await _shiftService.GenerateAsync(
                    instance,
                    now - instance.End > BackfillGrace,
                    cancellationToken).ConfigureAwait(false);
                if (report is not null)
                    Notify(report);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "交接班报告生成失败：Shift={Shift} Start={Start:yyyy-MM-dd HH:mm}",
                    instance.Shift.Name, instance.Start);
            }
        }

        // 日报：只在该自然日开始的所有班次都已结束后生成，跨天班次不会提前截断。
        for (var offset = DefaultLookbackDays; offset >= 0; offset--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var day = now.Date.AddDays(-offset);
            if (shifts.Any(item => item.Start.Date == day && item.End > now))
                continue;
            try
            {
                var report = _dailyService.EnsureForDate(day, backfill: now.Date > day);
                if (report is not null)
                    Notify(report);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "生产日报生成失败：Date={Date:yyyy-MM-dd}", day);
            }
        }

        // 周报：仅在完整自然周结束后生成。
        var weeks = Enumerable.Range(0, DefaultLookbackDays + 7)
            .Select(offset => AssistantWeeklyReportService.WeekStart(now.Date.AddDays(-offset)))
            .Distinct()
            .Where(weekStart => weekStart.AddDays(7) <= now)
            .OrderBy(item => item);
        foreach (var weekStart in weeks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var report = _weeklyService.EnsureForWeek(weekStart, backfill: true);
                if (report is not null)
                    Notify(report);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "生产周报生成失败：WeekStart={WeekStart:yyyy-MM-dd}", weekStart);
            }
        }
    }

    private void Notify(AssistantShiftReport report)
    {
        try { ReportGenerated?.Invoke(report); }
        catch (Exception ex) { Log.Warning(ex, "交接班报告事件订阅者失败"); }
    }
}
