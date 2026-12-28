using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Services;
using MainAPP.Helpers;
using MainAPP.Services;

namespace MainAPP.ViewModels;

/// <summary>
/// 主页上班次对比：读取采集服务的内存上班次缓存，无缓存时按 60 秒退避在后台查询历史库回填。
/// 回填成功的结果会按 deviceId|班次名 缓存复用，避免节流窗口内每 tick 回落为 0/—。
/// 结果通过回调推送给 HomeViewModel（同步缓存路径 + 异步回填路径均已封送回 UI 线程）。
/// </summary>
public sealed class LastShiftComparisonProvider : IDisposable
{
    private static readonly TimeSpan FallbackRetryInterval = TimeSpan.FromSeconds(60);

    private readonly IPlcDataAcquisitionService _plcService;
    private readonly IRuntimeMode _runtimeMode;
    private readonly IProductionHistoryReader? _productionHistory;
    private readonly AppSettings _appSettings;

    private readonly Dictionary<string, DateTime> _fallbackAttemptAtByKey = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 回填成功的上班次快照缓存（Key = deviceId|班次名）。
    /// 内存缓存（ShiftContext）为空时（如程序重启后），历史库回填的结果写回此处并在后续每个 UI tick 直接复用，
    /// 避免因 60 秒退避节流而回落为 0/— 造成闪烁。
    /// 仅缓存查询到数据的非空结果；空结果不缓存，继续按 60 秒节奏重试以便补上迟到数据。
    /// </summary>
    private readonly Dictionary<string, LastShiftSnapshot> _fallbackResultByKey = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _cts;

    public LastShiftComparisonProvider(
        IPlcDataAcquisitionService plcService,
        IRuntimeMode runtimeMode,
        IProductionHistoryReader? productionHistory,
        AppSettings appSettings)
    {
        _plcService = plcService;
        _runtimeMode = runtimeMode;
        _productionHistory = productionHistory;
        _appSettings = appSettings;
    }

    public void Refresh(string? deviceId, Action<LastShiftSnapshot> onResult)
    {
        if (string.IsNullOrEmpty(deviceId) || _plcService == null)
        {
            onResult(new LastShiftSnapshot("", 0, 0));
            return;
        }

        var (ok, ng, name) = _plcService.GetLastShiftSummary(deviceId);
        if (!string.IsNullOrEmpty(name))
        {
            onResult(new LastShiftSnapshot(name, ok, ng));
            return;
        }

        if (_productionHistory == null || _runtimeMode.IsRemote)
        {
            onResult(new LastShiftSnapshot("", 0, 0));
            return;
        }

        // 兜底查询在后台线程执行（本地模式 SQLite 24 小时历史查询，不能在 UI 线程同步跑）。
        var now = DateTime.Now;
        var currentShift = ShiftConfigResolver.ResolveCurrentShift(_appSettings.GetShiftsSnapshot(), now).Shift; // P0-1 修复 2026-09-02：后台线程禁止直接枚举 Shifts
        var fallbackKey = BuildFallbackKey(deviceId, currentShift?.Name);

        // 命中回填缓存：直接复用上次结果，避免每 tick 被 60 秒节流回落为 0/—（重启后上班次闪烁的根因）
        if (_fallbackResultByKey.TryGetValue(fallbackKey, out var cached))
        {
            onResult(cached);
            return;
        }

        if (_fallbackAttemptAtByKey.TryGetValue(fallbackKey, out var lastAttempt)
            && now - lastAttempt < FallbackRetryInterval)
        {
            onResult(new LastShiftSnapshot("", 0, 0));
            return;
        }
        _fallbackAttemptAtByKey[fallbackKey] = now;

        _cts?.Cancel();
        _cts?.Dispose();
        var cts = _cts = new CancellationTokenSource();
        var token = cts.Token;

        Task.Run(() =>
        {
            ProductionLog? lastOther;
            try
            {
                var logs = _productionHistory.QueryProductionLogs(now.AddDays(-1), now, deviceId);
                lastOther = FindLastOtherShiftLog(logs, currentShift?.Name);
            }
            catch (Exception ex)
            {
                Serilog.Log.Error(ex, "上班次产量回填查询失败（设备 {DeviceId}）", deviceId);
                return;
            }
            if (token.IsCancellationRequested) return;
            UiDispatcher.Dispatch(() =>
            {
                if (token.IsCancellationRequested) return;
                if (lastOther != null)
                {
                    // 写回回填缓存：后续 tick 直接复用，不再因节流回落为 0
                    var snapshot = new LastShiftSnapshot(lastOther.ShiftName, lastOther.OkProduction, lastOther.NgProduction);
                    _fallbackResultByKey[fallbackKey] = snapshot;
                    onResult(snapshot);
                }
                else
                {
                    onResult(new LastShiftSnapshot("", 0, 0));
                }
            });
        }, token).Forget();
    }

    /// <summary>取消在途兜底查询（设备切换时调用）。</summary>
    public void Cancel()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose() => Cancel();

    internal static string BuildFallbackKey(string deviceId, string? shiftName)
        => $"{deviceId}|{shiftName ?? string.Empty}";

    /// <summary>
    /// 在日志列表中找"时间上最近的、班次不同于当前班次"的最后一条快照（上班次产量回填用）。
    /// currentShiftName 为 null（无班次配置）时退化为取最近一条。
    /// </summary>
    internal static ProductionLog? FindLastOtherShiftLog(
        IReadOnlyList<ProductionLog> logs,
        string? currentShiftName)
        => logs
            .OrderByDescending(log => log.Timestamp)
            .FirstOrDefault(log => currentShiftName == null || log.ShiftName != currentShiftName);
}

/// <summary>上班次对比结果（无数据时 Name 为空）。</summary>
public sealed record LastShiftSnapshot(string Name, int Ok, int Ng);
