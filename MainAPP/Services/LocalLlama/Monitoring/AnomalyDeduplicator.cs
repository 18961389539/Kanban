namespace MainAPP.Services;

/// <summary>
/// 异常去重与「暂时忽略」：同一设备 + 同一规则 + 同一签名在抑制窗口内只提醒一次，
/// 避免检测周期持续触发导致重复弹窗。
/// </summary>
public sealed class AnomalyDeduplicator
{
    private readonly object _gate = new();
    private readonly Dictionary<string, DateTime> _lastNotified = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _ignoredUntil = new(StringComparer.Ordinal);

    public static string BuildKey(AnomalyEvent evt)
        => $"{evt.DeviceId}|{(int)evt.Rule}|{evt.Signature}";

    /// <summary>
    /// 判断本次是否应生成提醒；返回 true 时记录本次提醒时间。
    /// 处于忽略期或抑制窗口内返回 false。
    /// </summary>
    public bool ShouldNotify(AnomalyEvent evt, DateTime now, TimeSpan suppressionWindow)
    {
        var key = BuildKey(evt);
        lock (_gate)
        {
            if (_ignoredUntil.TryGetValue(key, out var ignoredUntil) && now < ignoredUntil)
                return false;
            if (_lastNotified.TryGetValue(key, out var last) && now - last < suppressionWindow)
                return false;
            _lastNotified[key] = now;
            return true;
        }
    }

    /// <summary>暂时忽略某个事件（设备 + 规则 + 签名），在 duration 内不再提醒。</summary>
    public void Ignore(AnomalyEvent evt, DateTime now, TimeSpan duration)
    {
        var key = BuildKey(evt);
        lock (_gate)
        {
            _ignoredUntil[key] = now + duration;
        }
    }

    public bool IsIgnored(AnomalyEvent evt, DateTime now)
    {
        var key = BuildKey(evt);
        lock (_gate)
        {
            return _ignoredUntil.TryGetValue(key, out var ignoredUntil) && now < ignoredUntil;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _lastNotified.Clear();
            _ignoredUntil.Clear();
        }
    }
}
