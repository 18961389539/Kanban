using System.Globalization;

namespace MainAPP.Services;

/// <summary>
/// 一次问答内收集到的全部证据。回答里的每个数值都必须绑定到这里的某条证据；
/// 设备名到设备 ID 的映射也在这里登记，用来发现"设备与数据交叉引用"。
/// </summary>
public sealed class AssistantEvidenceStore
{
    private readonly List<AssistantEvidence> _items = [];
    private readonly Dictionary<string, string> _deviceByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _deviceById = new(StringComparer.Ordinal);
    private int _sequence;

    public IReadOnlyList<AssistantEvidence> All => _items.ToList();

    public bool IsEmpty => _items.Count == 0;

    public int Count => _items.Count;

    /// <summary>本次问答覆盖的时间范围（由外部设定，用于回答里的时间范围校验）。</summary>
    public DateTime? WindowFrom { get; set; }

    public DateTime? WindowTo { get; set; }

    /// <summary>当前选中的设备名（"这台"指向它）。</summary>
    public string? SelectedDeviceName { get; set; }

    /// <summary>登记设备名与 ID。回答里出现的设备名据此解析，避免把别名当新设备。</summary>
    public void RegisterDevice(string deviceId, string? name)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return;
        var id = deviceId.Trim();
        _deviceById[id] = id;
        if (string.IsNullOrWhiteSpace(name))
            return;
        var key = name.Trim();
        _deviceByName[key] = id;
        _deviceById[key] = id;
    }

    /// <summary>解析回答里的设备名，返回登记的设备 ID；未登记时返回 null。</summary>
    public string? ResolveDevice(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        var key = name.Trim();
        return _deviceByName.TryGetValue(key, out var id) ? id : null;
    }

    /// <summary>已登记的全部设备显示名。</summary>
    public IReadOnlyList<string> DeviceNames => _deviceByName.Keys.OrderByDescending(name => name.Length).ToList();

    /// <summary>按设备 ID 取显示名；未登记时回退为 ID。</summary>
    public string DeviceDisplayName(string deviceId)
        => _deviceByName.FirstOrDefault(pair => string.Equals(pair.Value, deviceId, StringComparison.Ordinal)).Key ?? deviceId;

    /// <summary>添加一条证据；EvidenceId 留空时自动编号。</summary>
    public AssistantEvidence Add(AssistantEvidence evidence)
    {
        var id = string.IsNullOrWhiteSpace(evidence.EvidenceId)
            ? "E" + (++_sequence).ToString("D4", CultureInfo.InvariantCulture)
            : evidence.EvidenceId.Trim();
        var normalized = evidence with { EvidenceId = id };
        _items.Add(normalized);
        if (!string.IsNullOrWhiteSpace(normalized.DeviceId))
            _deviceById.TryAdd(normalized.DeviceId.Trim(), normalized.DeviceId.Trim());
        return normalized;
    }

    public void AddRange(IEnumerable<AssistantEvidence> evidences)
    {
        foreach (var evidence in evidences)
            Add(evidence);
    }

    public IReadOnlyList<AssistantEvidence> Find(string? deviceId, string? metric)
        => _items.Where(item =>
            (string.IsNullOrWhiteSpace(deviceId) || string.Equals(item.DeviceId, deviceId, StringComparison.Ordinal))
            && (string.IsNullOrWhiteSpace(metric) || string.Equals(item.Metric, metric, StringComparison.Ordinal)))
            .ToList();

    /// <summary>按指标与数值反查证据，返回数值匹配（含显示精度容差）的证据。</summary>
    public IReadOnlyList<AssistantEvidence> FindByMetricAndValue(string metric, decimal value, string? unit = null)
        => _items.Where(item =>
            string.Equals(item.Metric, metric, StringComparison.Ordinal)
            && (unit == null || string.Equals(item.Unit, unit, StringComparison.Ordinal))
            && Math.Abs(item.Value - value) <= item.Tolerance)
            .ToList();

    /// <summary>只看某个设备下的指标数值匹配。</summary>
    public IReadOnlyList<AssistantEvidence> FindByDeviceMetricValue(string deviceId, string metric, decimal value, string? unit = null)
        => FindByMetricAndValue(metric, value, unit)
            .Where(item => string.Equals(item.DeviceId, deviceId, StringComparison.Ordinal))
            .ToList();

    /// <summary>同一指标是否所有证据都属于同一台设备（无设备主语时据此判断归属）。</summary>
    public string? SoleDeviceFor(string metric)
    {
        var devices = _items
            .Where(item => string.Equals(item.Metric, metric, StringComparison.Ordinal))
            .Select(item => item.DeviceId)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return devices.Count == 1 ? devices[0] : null;
    }
}

/// <summary>
/// 一次问答内的证据库作用域。由工具代理实现，用 AsyncLocal 隔离并发问答，
/// 让同一问答的多个工具调用共享同一份证据库。
/// </summary>
public interface IAssistantEvidenceScope
{
    AssistantEvidenceStore? Current { get; }

    void Begin(AssistantEvidenceStore store);

    void End();
}
