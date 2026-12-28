using System.Text;
using System.Text.Json;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>
/// 只读查询工具的短期结果缓存（P1-07）：相同工具、相同参数、相同设备的重复查询直接复用，
/// 避免模型反复试探同一份数据。实时类结果只缓存数秒，历史数据缓存稍长，跨请求不会长期使用过期结论。
/// </summary>
public sealed class AssistantQueryCache
{
    public const int DefaultMaxEntries = 256;

    /// <summary>实时状态类结果的最长缓存时间（与时效提示保持一致）。</summary>
    public static readonly TimeSpan RealtimeTtl = TimeSpan.FromSeconds(5);

    /// <summary>历史与快照类查询的默认缓存时间。</summary>
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly int _maxEntries;
    private long _hits;
    private long _misses;
    private long _invalidations;

    public AssistantQueryCache(int maxEntries = DefaultMaxEntries)
        => _maxEntries = Math.Max(1, maxEntries);

    public int Count
    {
        get
        {
            lock (_gate)
                return _entries.Count;
        }
    }

    public long Hits => Interlocked.Read(ref _hits);

    public long Misses => Interlocked.Read(ref _misses);

    public long Invalidations => Interlocked.Read(ref _invalidations);

    public bool TryGet(string tool, string? argumentsJson, DateTime now, out string result)
        => TryGet(tool, argumentsJson, null, now, out result);

    public bool TryGet(string tool, string? argumentsJson, string? selectedDeviceName, DateTime now, out string result)
    {
        var key = BuildKey(tool, argumentsJson, selectedDeviceName);
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var entry) && now <= entry.ExpiresAt)
            {
                result = entry.Result;
                Interlocked.Increment(ref _hits);
                return true;
            }

            if (entry != null)
                _entries.Remove(key);
        }

        Interlocked.Increment(ref _misses);
        result = "";
        return false;
    }

    public void Set(string tool, string? argumentsJson, DateTime now, string result, TimeSpan? ttl = null)
        => Set(tool, argumentsJson, null, now, result, ttl);

    public void Set(
        string tool,
        string? argumentsJson,
        string? selectedDeviceName,
        DateTime now,
        string result,
        TimeSpan? ttl = null)
    {
        if (!IsCacheable(tool) || string.IsNullOrWhiteSpace(result))
            return;
        var normalizedArgs = NormalizeArguments(argumentsJson);
        var normalizedDevice = (selectedDeviceName ?? "").Trim();
        var key = BuildKey(tool, argumentsJson, selectedDeviceName);
        var lifetime = ttl ?? TtlFor(tool);
        lock (_gate)
        {
            if (_entries.Count >= _maxEntries)
                PruneLocked(now);
            _entries[key] = new Entry(tool.Trim(), normalizedArgs, normalizedDevice, result, now + lifetime);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (_entries.Count > 0)
                Interlocked.Add(ref _invalidations, _entries.Count);
            _entries.Clear();
        }
    }

    /// <summary>按设备主动失效缓存（匹配设备上下文、参数中的设备名，或无设备过滤的全局查询）。</summary>
    public int InvalidateDevice(string? deviceName)
    {
        var target = (deviceName ?? "").Trim();
        if (target.Length == 0)
            return 0;

        lock (_gate)
        {
            var keys = _entries
                .Where(pair =>
                    string.Equals(pair.Value.SelectedDeviceName, target, StringComparison.OrdinalIgnoreCase)
                    || pair.Value.SelectedDeviceName.Length == 0
                    || pair.Value.ArgumentsJson.Contains(target, StringComparison.OrdinalIgnoreCase))
                .Select(pair => pair.Key)
                .ToList();
            foreach (var key in keys)
                _entries.Remove(key);
            if (keys.Count > 0)
                Interlocked.Add(ref _invalidations, keys.Count);
            return keys.Count;
        }
    }

    /// <summary>执行业务写操作后主动失效相关只读缓存，避免后续问答继续读到操作前快照。</summary>
    public int InvalidateAfterAction(string? actionToolName, string? deviceName = null)
    {
        if (string.IsNullOrWhiteSpace(actionToolName))
            return 0;

        var target = (deviceName ?? "").Trim();
        lock (_gate)
        {
            var keys = _entries
                .Where(pair =>
                    pair.Value.Tool is "list_runtime" or "list_work_orders" or "list_alarms"
                    || pair.Value.Tool.StartsWith("query_", StringComparison.Ordinal)
                    || (target.Length > 0 && (
                        string.Equals(pair.Value.SelectedDeviceName, target, StringComparison.OrdinalIgnoreCase)
                        || pair.Value.ArgumentsJson.Contains(target, StringComparison.OrdinalIgnoreCase))))
                .Select(pair => pair.Key)
                .ToList();
            foreach (var key in keys)
                _entries.Remove(key);
            if (keys.Count > 0)
                Interlocked.Add(ref _invalidations, keys.Count);
            return keys.Count;
        }
    }

    public static bool IsCacheable(string? tool)
    {
        if (string.IsNullOrWhiteSpace(tool))
            return false;
        if (tool.StartsWith("query_", StringComparison.Ordinal)
            || tool.StartsWith("list_", StringComparison.Ordinal)
            || tool.StartsWith("read_", StringComparison.Ordinal))
            return true;
        // P1-05 质量分析工具为只读历史统计结果，同样可缓存，避免模型重复计算同一窗口。
        return Array.IndexOf(AssistantQualityVocabulary.ToolNames, tool) >= 0;
    }

    public static TimeSpan TtlFor(string? tool)
    {
        if (string.IsNullOrWhiteSpace(tool))
            return DefaultTtl;
        return tool is "list_runtime" or "list_work_orders" or "list_alarms"
            ? RealtimeTtl
            : DefaultTtl;
    }

    public static string BuildKey(string tool, string? argumentsJson, string? selectedDeviceName)
        => (tool ?? "").Trim() + "\u001F" + NormalizeArguments(argumentsJson) + "\u001F" + (selectedDeviceName ?? "").Trim();

    /// <summary>
    /// 规范化工具参数：合法 JSON 对象按键名排序并去掉空白，等价参数（键顺序不同、空白不同）得到同一个缓存键；
    /// 非法 JSON 退化为去首尾空白并压缩连续空白。
    /// </summary>
    public static string NormalizeArguments(string? argumentsJson)
    {
        var text = (argumentsJson ?? "").Trim();
        if (text.Length == 0)
            return "{}";
        try
        {
            using var document = JsonDocument.Parse(text);
            var builder = new StringBuilder();
            WriteCanonical(document.RootElement, builder);
            return builder.ToString();
        }
        catch (JsonException)
        {
            return CollapseWhitespace(text);
        }
    }

    private static void WriteCanonical(JsonElement element, StringBuilder builder)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                builder.Append('{');
                var first = true;
                foreach (var property in element.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal))
                {
                    if (!first)
                        builder.Append(',');
                    first = false;
                    builder.Append('"').Append(Escape(property.Name)).Append("\":");
                    WriteCanonical(property.Value, builder);
                }

                builder.Append('}');
                break;
            case JsonValueKind.Array:
                builder.Append('[');
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    if (index++ > 0)
                        builder.Append(',');
                    WriteCanonical(item, builder);
                }

                builder.Append(']');
                break;
            case JsonValueKind.String:
                builder.Append('"').Append(Escape(element.GetString() ?? "")).Append('"');
                break;
            case JsonValueKind.Number:
                builder.Append(element.GetRawText());
                break;
            case JsonValueKind.True:
                builder.Append("true");
                break;
            case JsonValueKind.False:
                builder.Append("false");
                break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                builder.Append("null");
                break;
            default:
                builder.Append(element.GetRawText());
                break;
        }
    }

    private static string Escape(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string CollapseWhitespace(string text)
    {
        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }

    private void PruneLocked(DateTime now)
    {
        var expired = _entries.Where(pair => now > pair.Value.ExpiresAt)
            .Select(pair => pair.Key)
            .ToList();
        foreach (var key in expired)
            _entries.Remove(key);
        if (_entries.Count < _maxEntries)
            return;
        var oldest = _entries.OrderBy(pair => pair.Value.ExpiresAt).First().Key;
        _entries.Remove(oldest);
    }

    private sealed record Entry(string Tool, string ArgumentsJson, string SelectedDeviceName, string Result, DateTime ExpiresAt);
}
