using System.Globalization;
using System.IO;
using System.Text.Json;
using Kanban.Collector.Core.Services;

namespace MainAPP.Services;

/// <summary>四层记忆里三条持久化记忆的类型；当前对话不落盘，由 AssistantConversation 的 _transcript 持有。</summary>
public static class AssistantMemoryKind
{
    /// <summary>短期记忆：最近关注的设备、分析任务、关注任务；带过期时间，默认 7 天可配置。</summary>
    public const string ShortTerm = "short_term";

    /// <summary>用户记忆：常用指标、偏好图表等；长期保留。</summary>
    public const string User = "user";

    /// <summary>设备记忆：故障、维修及已确认知识；长期保留。</summary>
    public const string Device = "device";
}

/// <summary>一条持久化记忆（assistant_memory.json）。</summary>
public sealed class AssistantMemoryEntry
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = AssistantMemoryKind.ShortTerm;
    public string Content { get; set; } = "";

    /// <summary>关联设备名；不关联设备时为空。</summary>
    public string Device { get; set; } = "";

    /// <summary>主题：关注任务的问题、最近关注设备 / 最近分析任务等。</summary>
    public string Topic { get; set; } = "";

    /// <summary>用户记忆里的常用指标。</summary>
    public string Metric { get; set; } = "";

    /// <summary>用户记忆里的偏好图表类型：line / bar / pie。</summary>
    public string ChartType { get; set; } = "";

    /// <summary>关注任务的重新查询工具名；非关注任务为空。</summary>
    public string QueryTool { get; set; } = "";

    /// <summary>关注任务的重新查询参数 JSON。</summary>
    public string QueryArgumentsJson { get; set; } = "";

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>最近一次被查询或使用的时间。</summary>
    public DateTime? LastUsedAt { get; set; }

    /// <summary>短期记忆的过期时间；用户记忆 / 设备记忆为空（长期）。</summary>
    public DateTime? ExpiresAt { get; set; }

    /// <summary>这条记忆所引用数据的查询时间；实时状态只在查询时刻有效。</summary>
    public DateTime? ObservedAt { get; set; }

    /// <summary>这条记忆所引用数据的有效期；到点后必须重新查询，不得直接引用旧值。</summary>
    public DateTime? ValidUntil { get; set; }

    public int UseCount { get; set; }

    /// <summary>是否已确认（设备知识经人工确认 / 工具保存为 true）。</summary>
    public bool Confirmed { get; set; } = true;

    /// <summary>来源：user（用户要求）/ assistant（工具）/ auto（自动记录）/ action（业务写入）。</summary>
    public string Source { get; set; } = "assistant";

    public bool IsWatch => string.Equals(Kind, AssistantMemoryKind.ShortTerm, StringComparison.Ordinal)
        && QueryTool.Length > 0;
}

/// <summary>保存一条记忆所需的字段（由存储层负责编号、去重、过期时间与上限）。</summary>
public sealed record AssistantMemoryDraft(
    string Kind,
    string Content,
    string Device = "",
    string Topic = "",
    string Metric = "",
    string ChartType = "",
    string QueryTool = "",
    string QueryArgumentsJson = "",
    DateTime? ObservedAt = null,
    DateTime? ValidUntil = null,
    string Source = "assistant",
    bool Confirmed = true);

public sealed class AssistantMemoryData
{
    public List<AssistantMemoryEntry> Entries { get; set; } = [];
}

/// <summary>
/// AI 助手长期/短期记忆的本地存储（配置目录下 assistant_memory.json）：
/// - 短期记忆到期自动失效（默认 7 天，可通过 AppSettings.AssistantShortTermMemoryDays 配置）；
/// - 用户记忆、设备记忆长期保留；
/// - 同一类型的重复条目按设备/主题/内容去重并刷新时间；
/// - 原子写入，损坏文件回退为空，不阻断问答。
/// </summary>
public sealed class AssistantMemoryStore
{
    public const string FileName = "assistant_memory.json";
    public const int DefaultShortTermDays = 7;
    public const int MinShortTermDays = 1;
    public const int MaxShortTermDays = 365;
    public const int MaxEntriesPerKind = 200;
    public const int MaxContentLength = 500;
    public const int MaxDeviceLength = 80;
    public const int MaxTopicLength = 120;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _path;
    private readonly Func<int> _shortTermDays;
    private readonly object _gate = new();

    public AssistantMemoryStore(AppSettings settings)
        : this(settings.GetFilePath(FileName), () => settings.AssistantShortTermMemoryDays)
    {
    }

    public AssistantMemoryStore(string path, Func<int>? shortTermDays = null)
    {
        _path = path;
        _shortTermDays = shortTermDays ?? (() => DefaultShortTermDays);
    }

    public string FilePath => _path;

    /// <summary>短期记忆保留天数（1~365，默认 7）。</summary>
    public int ShortTermDays => NormalizeDays(_shortTermDays());

    public static int NormalizeDays(int days)
        => days <= 0 ? DefaultShortTermDays : Math.Clamp(days, MinShortTermDays, MaxShortTermDays);

    /// <summary>全部记忆（含已过期，仅供排查/测试）；正常读取请用 Active。</summary>
    public IReadOnlyList<AssistantMemoryEntry> Snapshot()
    {
        lock (_gate)
            return Load().Entries.ToList();
    }

    /// <summary>当前有效的记忆，按更新时间倒序；到期短期记忆不返回。</summary>
    public IReadOnlyList<AssistantMemoryEntry> Active(DateTime now)
    {
        lock (_gate)
        {
            return Load().Entries
                .Where(entry => !IsExpired(entry, now))
                .OrderByDescending(entry => entry.UpdatedAt)
                .ToList();
        }
    }

    public static bool IsExpired(AssistantMemoryEntry entry, DateTime now)
        => entry.ExpiresAt is DateTime expires && expires <= now;

    /// <summary>删除已过期条目并执行容量上限，写回文件。</summary>
    public void Prune(DateTime now)
    {
        lock (_gate)
        {
            var data = Load();
            var before = data.Entries.Count;
            data.Entries.RemoveAll(entry => IsExpired(entry, now));
            TrimCaps(data);
            if (data.Entries.Count != before)
                Save(data);
        }
    }

    /// <summary>保存或更新一条记忆，返回落盘后的条目。</summary>
    public AssistantMemoryEntry Save(AssistantMemoryDraft draft, DateTime now)
    {
        var kind = NormalizeKind(draft.Kind);
        var content = NormalizeText(draft.Content, MaxContentLength);
        if (content.Length == 0)
            throw new ArgumentException("Memory content is required.", nameof(draft));
        var device = NormalizeText(draft.Device, MaxDeviceLength);
        var topic = NormalizeText(draft.Topic, MaxTopicLength);
        var metric = NormalizeText(draft.Metric, 60);
        var chartType = NormalizeText(draft.ChartType, 16).ToLowerInvariant();
        var queryTool = NormalizeText(draft.QueryTool, 64);
        var queryArgs = NormalizeJson(draft.QueryArgumentsJson);
        var source = NormalizeText(draft.Source, 24);
        var expiresAt = kind == AssistantMemoryKind.ShortTerm ? now.AddDays(ShortTermDays) : (DateTime?)null;
        var observedAt = draft.ObservedAt ?? now;
        var validUntil = draft.ValidUntil ?? (kind == AssistantMemoryKind.ShortTerm ? expiresAt : null);

        lock (_gate)
        {
            var data = Load();
            data.Entries.RemoveAll(entry => IsExpired(entry, now));
            var existing = data.Entries.FirstOrDefault(entry => SameEntry(entry, kind, device, topic, content));
            if (existing != null)
            {
                existing.Kind = kind;
                existing.Content = content;
                existing.Device = device;
                existing.Topic = topic;
                existing.Metric = metric;
                existing.ChartType = chartType;
                existing.QueryTool = queryTool;
                existing.QueryArgumentsJson = queryArgs;
                existing.UpdatedAt = now;
                existing.ExpiresAt = expiresAt;
                existing.ObservedAt = observedAt;
                existing.ValidUntil = validUntil;
                existing.Source = source;
                existing.Confirmed = draft.Confirmed;
                existing.UseCount++;
                Save(data);
                return existing;
            }

            var entry = new AssistantMemoryEntry
            {
                Id = NextId(data.Entries),
                Kind = kind,
                Content = content,
                Device = device,
                Topic = topic,
                Metric = metric,
                ChartType = chartType,
                QueryTool = queryTool,
                QueryArgumentsJson = queryArgs,
                CreatedAt = now,
                UpdatedAt = now,
                ExpiresAt = expiresAt,
                ObservedAt = observedAt,
                ValidUntil = validUntil,
                UseCount = 1,
                Confirmed = draft.Confirmed,
                Source = source,
            };
            data.Entries.Add(entry);
            TrimCaps(data);
            Save(data);
            return entry;
        }
    }

    /// <summary>关注任务自动重查后刷新使用时间与数据有效期。</summary>
    public bool MarkRefreshed(string id, DateTime now, DateTime validUntil)
    {
        lock (_gate)
        {
            var data = Load();
            var entry = data.Entries.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
            if (entry == null)
                return false;
            entry.LastUsedAt = now;
            entry.ObservedAt = now;
            entry.ValidUntil = validUntil;
            entry.UseCount++;
            Save(data);
            return true;
        }
    }

    public bool Forget(string id)
    {
        var key = (id ?? "").Trim();
        if (key.Length == 0)
            return false;
        lock (_gate)
        {
            var data = Load();
            var removed = data.Entries.RemoveAll(entry => string.Equals(entry.Id, key, StringComparison.OrdinalIgnoreCase));
            if (removed == 0)
                return false;
            Save(data);
            return true;
        }
    }

    public static string NormalizeKind(string? kind)
    {
        var value = (kind ?? "").Trim().ToLowerInvariant();
        return value switch
        {
            AssistantMemoryKind.User or "user_memory" or "preference" => AssistantMemoryKind.User,
            AssistantMemoryKind.Device or "device_memory" or "knowledge" => AssistantMemoryKind.Device,
            AssistantMemoryKind.ShortTerm or "short" or "watch" => AssistantMemoryKind.ShortTerm,
            _ => AssistantMemoryKind.User,
        };
    }

    private static bool SameEntry(AssistantMemoryEntry entry, string kind, string device, string topic, string content)
    {
        if (!string.Equals(entry.Kind, kind, StringComparison.Ordinal))
            return false;
        if (!string.Equals(entry.Device, device, StringComparison.OrdinalIgnoreCase))
            return false;
        if (kind == AssistantMemoryKind.ShortTerm)
        {
            // 关注任务按设备+主题去重；最近设备/分析任务也算主题+内容。
            if (entry.IsWatch)
                return string.Equals(entry.Topic, topic, StringComparison.OrdinalIgnoreCase);
            return string.Equals(entry.Topic, topic, StringComparison.OrdinalIgnoreCase)
                && string.Equals(entry.Content, content, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(entry.Content, content, StringComparison.OrdinalIgnoreCase);
    }

    private void TrimCaps(AssistantMemoryData data)
    {
        foreach (var group in data.Entries.GroupBy(entry => entry.Kind, StringComparer.Ordinal).ToList())
        {
            if (group.Count() <= MaxEntriesPerKind)
                continue;
            var victims = group
                .OrderByDescending(entry => entry.UpdatedAt)
                .Skip(MaxEntriesPerKind)
                .Select(entry => entry.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            data.Entries.RemoveAll(entry => victims.Contains(entry.Id));
        }
    }

    private static string NextId(IReadOnlyList<AssistantMemoryEntry> entries)
    {
        var max = 0;
        foreach (var entry in entries)
        {
            var id = entry.Id ?? "";
            if (id.Length < 2 || (id[0] != 'M' && id[0] != 'm'))
                continue;
            if (int.TryParse(id.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > max)
                max = number;
        }

        return "M" + (max + 1).ToString("0000", CultureInfo.InvariantCulture);
    }

    private static string NormalizeText(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        var trimmed = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static string NormalizeJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return "";
        var trimmed = json.Trim();
        if (trimmed.Length > 2000)
            return "";
        try
        {
            using var document = JsonDocument.Parse(trimmed);
            return document.RootElement.ValueKind == JsonValueKind.Object ? trimmed : "";
        }
        catch (JsonException)
        {
            return "";
        }
    }

    private AssistantMemoryData Load()
    {
        if (!File.Exists(_path))
            return new AssistantMemoryData();
        try
        {
            var json = File.ReadAllText(_path);
            var data = JsonSerializer.Deserialize<AssistantMemoryData>(json, JsonOptions) ?? new AssistantMemoryData();
            data.Entries ??= [];
            data.Entries.RemoveAll(entry => entry == null || string.IsNullOrWhiteSpace(entry.Id) || string.IsNullOrWhiteSpace(entry.Content));
            return data;
        }
        catch (IOException)
        {
            return new AssistantMemoryData();
        }
        catch (UnauthorizedAccessException)
        {
            return new AssistantMemoryData();
        }
        catch (JsonException)
        {
            return new AssistantMemoryData();
        }
    }

    private void Save(AssistantMemoryData data)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(data, JsonOptions));
        File.Move(temp, _path, overwrite: true);
    }
}
