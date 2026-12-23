using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>
/// AI 助手记忆服务：负责四层记忆里的三层（短期 / 用户 / 设备）的工具调用、
/// 上下文注入与关注任务重新查询编排；当前对话仍由 AssistantConversation 的 _transcript 负责。
/// 规则：
/// - 短期记忆（最近关注设备、分析任务、关注任务）默认 7 天过期，天数可配置；
/// - 用户记忆与设备记忆长期保留，但也只作线索；
/// - 实时状态（当前运行/报警/班次/工单进度）必须重新查询，不能引用记忆或旧回答里的值。
/// </summary>
public sealed class AssistantMemoryService
{
    public const int MaxPromptChars = 1600;
    public const int MaxFreshTasks = 2;
    public const int MaxShortTermLines = 6;
    public const int MaxUserLines = 8;
    public const int MaxDeviceLines = 8;
    public const int MaxQuestionLength = 120;

    /// <summary>写入工具参数的 JSON 不转义中文，便于模型和日志直接读懂设备名与周期。</summary>
    private static readonly JsonSerializerOptions ReadableJson = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static readonly TimeSpan RealtimeValidFor = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan HistoryValidFor = TimeSpan.FromHours(24);

    private static readonly string[] WatchTools =
    [
        "query_output", "query_alarm_duration", "query_oee", "query_downtime",
        "list_alarms", "list_status", "list_defects", "list_snapshots", "list_runtime", "list_work_orders",
    ];

    private static readonly HashSet<string> RealtimeTools = new(StringComparer.Ordinal)
    {
        "list_runtime", "list_work_orders",
    };

    private static readonly HashSet<string> MixedTools = new(StringComparer.Ordinal)
    {
        "list_alarms",
    };

    private readonly AssistantMemoryStore _store;

    public AssistantMemoryService(AssistantMemoryStore store) => _store = store;

    public AssistantMemoryStore Store => _store;

    // ──────────────────────────── 工具调用 ────────────────────────────

    public string ExecuteTool(string name, string argumentsJson, DateTime now, string? selectedDeviceName)
    {
        return name switch
        {
            AssistantActionPolicy.ToolSaveMemory => SaveMemory(argumentsJson, now, selectedDeviceName),
            AssistantActionPolicy.ToolFollowTopic => FollowTopic(argumentsJson, now, selectedDeviceName),
            AssistantActionPolicy.ToolListMemories => ListMemories(argumentsJson, now),
            AssistantActionPolicy.ToolForgetMemory => ForgetMemory(argumentsJson),
            _ => AssistantMemoryVocabulary.MemoryNotConfigured,
        };
    }

    private string SaveMemory(string json, DateTime now, string? selectedDeviceName)
    {
        var content = Arg(json, "content");
        if (content.Length == 0)
            return AssistantMemoryVocabulary.ContentRequired;
        var device = ResolveDevice(Arg(json, "device"), selectedDeviceName);
        var kind = ParseKind(Arg(json, "kind"), device.Length > 0 ? AssistantMemoryKind.Device : AssistantMemoryKind.User);
        if (kind == null)
            return AssistantMemoryVocabulary.KindInvalid;
        var metric = Arg(json, "metric");
        var chartType = NormalizeChartType(Arg(json, "chart_type"));
        var topic = Arg(json, "topic");
        if (kind == AssistantMemoryKind.ShortTerm && topic.Length == 0)
            topic = AssistantMemoryVocabulary.LabelShortTerm;

        try
        {
            var entry = _store.Save(new AssistantMemoryDraft(
                kind,
                content,
                Device: device,
                Topic: topic,
                Metric: metric,
                ChartType: chartType,
                ObservedAt: now,
                ValidUntil: null,
                Source: "assistant"), now);
            var summary = Summary(entry);
            return AssistantMemoryVocabulary.Saved(
                AssistantMemoryVocabulary.KindLabel(entry.Kind, entry.IsWatch),
                entry.Id,
                summary);
        }
        catch (IOException)
        {
            return AssistantMemoryVocabulary.MemorySaveFailed;
        }
        catch (UnauthorizedAccessException)
        {
            return AssistantMemoryVocabulary.MemorySaveFailed;
        }
        catch (ArgumentException)
        {
            return AssistantMemoryVocabulary.ContentRequired;
        }
    }

    private string FollowTopic(string json, DateTime now, string? selectedDeviceName)
    {
        var device = ResolveDevice(Arg(json, "device"), selectedDeviceName);
        if (device.Length == 0)
            return AssistantMemoryVocabulary.WatchDeviceRequired;
        var topic = Arg(json, "topic");
        if (topic.Length == 0)
            return AssistantMemoryVocabulary.WatchTopicRequired;

        var tool = NormalizeWatchTool(Arg(json, "query_tool"), topic);
        var args = NormalizeWatchArguments(Arg(json, "query_arguments"), device, tool);
        try
        {
            var entry = _store.Save(new AssistantMemoryDraft(
                AssistantMemoryKind.ShortTerm,
                $"{device} {topic}",
                Device: device,
                Topic: topic,
                QueryTool: tool,
                QueryArgumentsJson: args,
                ObservedAt: now,
                ValidUntil: now.Add(ValidityFor(tool)),
                Source: "assistant"), now);
            var expires = entry.ExpiresAt ?? now.AddDays(_store.ShortTermDays);
            return AssistantMemoryVocabulary.WatchSaved(entry.Id, device, topic, expires, tool);
        }
        catch (IOException)
        {
            return AssistantMemoryVocabulary.MemorySaveFailed;
        }
        catch (UnauthorizedAccessException)
        {
            return AssistantMemoryVocabulary.MemorySaveFailed;
        }
    }

    private string ListMemories(string json, DateTime now)
    {
        var kind = ParseKind(Arg(json, "kind"), defaultKind: null);
        var device = Arg(json, "device");
        var entries = _store.Active(now)
            .Where(entry => kind == null || string.Equals(entry.Kind, kind, StringComparison.Ordinal))
            .Where(entry => device.Length == 0 || string.Equals(entry.Device, device, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (entries.Count == 0)
            return AssistantMemoryVocabulary.NoMemories;
        var lines = new List<string>(entries.Count);
        foreach (var entry in entries)
            lines.Add(DescribeListItem(entry));
        return string.Join("\n", lines);
    }

    private string ForgetMemory(string json)
    {
        var id = Arg(json, "id");
        if (id.Length == 0)
            return AssistantMemoryVocabulary.ForgetIdRequired;
        return _store.Forget(id)
            ? AssistantMemoryVocabulary.Deleted(id)
            : AssistantMemoryVocabulary.NotFound(id);
    }

    // ──────────────────────────── 自动记录 ────────────────────────────

    /// <summary>一次问答成功后记下最近关注的设备与分析任务（短期记忆，到期自动失效）。</summary>
    public void NoteActivity(string question, string? deviceName, IReadOnlyCollection<string> toolsUsed, DateTime now)
    {
        try
        {
            var device = NormalizeDeviceName(deviceName);
            if (device.Length > 0)
                _store.Save(new AssistantMemoryDraft(
                    AssistantMemoryKind.ShortTerm,
                    device,
                    Device: device,
                    Topic: AssistantMemoryVocabulary.TopicRecentDevice,
                    Source: "auto"), now);
            var text = NormalizeQuestion(question);
            if (text.Length > 0 && (toolsUsed.Count > 0 || device.Length > 0))
                _store.Save(new AssistantMemoryDraft(
                    AssistantMemoryKind.ShortTerm,
                    text,
                    Device: device,
                    Topic: AssistantMemoryVocabulary.TopicAnalysisTask,
                    Source: "auto"), now);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (JsonException)
        {
        }
    }

    /// <summary>维修工单/维修备注/质量调查成功写入后，把结论记进设备记忆（长期）。</summary>
    public void NoteAction(
        string tool,
        string argumentsJson,
        AssistantActionResult result,
        DateTime now,
        string? selectedDeviceName)
    {
        if (result.Outcome is not (AssistantActionOutcome.Executed or AssistantActionOutcome.Duplicate))
            return;
        var label = tool switch
        {
            AssistantActionPolicy.ToolCreateMaintenanceOrder => AssistantMemoryVocabulary.ActionLabelMaintenanceOrder,
            AssistantActionPolicy.ToolAddMaintenanceNote => AssistantMemoryVocabulary.ActionLabelMaintenanceNote,
            AssistantActionPolicy.ToolCreateQualityInvestigation => AssistantMemoryVocabulary.ActionLabelQualityInvestigation,
            _ => "",
        };
        if (label.Length == 0)
            return;
        var device = ResolveDevice(Arg(argumentsJson, "device"), selectedDeviceName);
        if (device.Length == 0)
            return;
        try
        {
            _store.Save(new AssistantMemoryDraft(
                AssistantMemoryKind.Device,
                AssistantMemoryVocabulary.ActionMemoryContent(label, result.Message),
                Device: device,
                Topic: label,
                ObservedAt: now,
                ValidUntil: null,
                Source: "action"), now);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    // ──────────────────────────── 上下文注入 ────────────────────────────

    /// <summary>把有效记忆整理成发给模型的线索块；没有记忆时返回空串。</summary>
    public string BuildContext(DateTime now, string? selectedDeviceName, string question)
    {
        var active = _store.Active(now);
        if (active.Count == 0)
            return "";
        var selected = NormalizeDeviceName(selectedDeviceName);
        var watches = active.Where(entry => entry.IsWatch)
            .OrderByDescending(entry => entry.UpdatedAt)
            .Take(8)
            .ToList();
        var shorts = active.Where(entry => entry.Kind == AssistantMemoryKind.ShortTerm && !entry.IsWatch)
            .OrderByDescending(entry => entry.UpdatedAt)
            .Take(MaxShortTermLines)
            .ToList();
        var users = active.Where(entry => entry.Kind == AssistantMemoryKind.User)
            .OrderByDescending(entry => entry.UpdatedAt)
            .Take(MaxUserLines)
            .ToList();
        var devices = active.Where(entry => entry.Kind == AssistantMemoryKind.Device)
            .OrderBy(entry => selected.Length > 0 && string.Equals(entry.Device, selected, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenByDescending(entry => entry.UpdatedAt)
            .Take(MaxDeviceLines)
            .ToList();

        var builder = new StringBuilder();
        builder.AppendLine(AssistantMemoryVocabulary.PromptHeader);

        void Append(string header, IEnumerable<string> lines)
        {
            if (builder.Length >= MaxPromptChars)
                return;
            builder.AppendLine(header);
            foreach (var line in lines)
            {
                if (builder.Length + line.Length > MaxPromptChars)
                    return;
                builder.AppendLine(line);
            }
        }

        if (watches.Count > 0)
        {
            Append(AssistantMemoryVocabulary.PromptWatchHeader, watches.Select(entry =>
                AssistantMemoryVocabulary.WatchLine(
                    entry.Id,
                    DisplayDevice(entry.Device),
                    entry.Topic,
                    entry.CreatedAt,
                    entry.ExpiresAt ?? entry.UpdatedAt.AddDays(_store.ShortTermDays))));
        }

        if (shorts.Count > 0)
        {
            Append(AssistantMemoryVocabulary.PromptShortHeader, shorts.Select(entry =>
                AssistantMemoryVocabulary.ShortLine(
                    AssistantMemoryVocabulary.LabelShortTerm,
                    DisplayDevice(entry.Device),
                    entry.Content,
                    entry.UpdatedAt,
                    entry.ExpiresAt ?? entry.UpdatedAt.AddDays(_store.ShortTermDays))));
        }

        if (users.Count > 0)
        {
            Append(AssistantMemoryVocabulary.PromptUserHeader, users.Select(entry =>
                AssistantMemoryVocabulary.UserLine(UserLine(entry))));
        }

        if (devices.Count > 0)
        {
            Append(AssistantMemoryVocabulary.PromptDeviceHeader, devices.Select(entry =>
                AssistantMemoryVocabulary.DeviceLine(DisplayDevice(entry.Device), entry.Content, entry.UpdatedAt)));
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// 找出与当前问题相关的关注任务：
    /// 明确提到设备/主题的优先；用户使用“昨天那个问题怎么样了”等追问措辞时，
    /// 取最近更新的关注任务（最多 2 条），由会话层重新查询最新数据。
    /// </summary>
    public IReadOnlyList<AssistantMemoryEntry> MatchWatchTasks(DateTime now, string question, string? selectedDeviceName)
    {
        if (string.IsNullOrWhiteSpace(question))
            return [];
        var watches = _store.Active(now)
            .Where(entry => entry.IsWatch)
            .OrderByDescending(entry => entry.UpdatedAt)
            .ToList();
        if (watches.Count == 0)
            return [];
        var selected = NormalizeDeviceName(selectedDeviceName);
        var scored = new List<(AssistantMemoryEntry Entry, int Score, int Order)>();
        for (var index = 0; index < watches.Count; index++)
        {
            var entry = watches[index];
            var score = 0;
            if (entry.Device.Length > 0 && question.Contains(entry.Device, StringComparison.OrdinalIgnoreCase))
                score += 3;
            score += TopicScore(entry.Topic, question);
            if (selected.Length > 0 && string.Equals(entry.Device, selected, StringComparison.OrdinalIgnoreCase))
                score += 1;
            scored.Add((entry, score, index));
        }

        var matched = scored.Where(item => item.Score > 0)
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Order)
            .Select(item => item.Entry)
            .ToList();
        if (matched.Count == 0)
        {
            var followUp = AssistantMemoryVocabulary.FollowUpHints
                .Any(hint => question.Contains(hint, StringComparison.OrdinalIgnoreCase));
            if (!followUp)
                return [];
            matched = watches;
        }

        return matched.Take(MaxFreshTasks).ToList();
    }

    public void MarkWatchRefreshed(AssistantMemoryEntry entry, DateTime now)
    {
        try
        {
            _store.MarkRefreshed(entry.Id, now, now.Add(ValidityFor(entry.QueryTool)));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    // ──────────────────────────── 工具结果时效 ────────────────────────────

    public static bool IsMemoryTool(string name)
        => name is AssistantActionPolicy.ToolSaveMemory
            or AssistantActionPolicy.ToolFollowTopic
            or AssistantActionPolicy.ToolListMemories
            or AssistantActionPolicy.ToolForgetMemory;

    public static bool IsRealtimeTool(string name) => RealtimeTools.Contains(name);

    public static bool IsMixedTool(string name) => MixedTools.Contains(name);

    public static bool IsDataTool(string name)
    {
        if (string.IsNullOrEmpty(name) || IsMemoryTool(name))
            return false;
        if (Array.IndexOf(AssistantQualityVocabulary.ToolNames, name) >= 0)
            return true;
        return name.StartsWith("query_", StringComparison.Ordinal)
            || name.StartsWith("list_", StringComparison.Ordinal)
            || name.StartsWith("read_", StringComparison.Ordinal)
            || name.StartsWith("web_", StringComparison.Ordinal);
    }

    public static TimeSpan ValidityFor(string toolName)
        => IsRealtimeTool(toolName) || IsMixedTool(toolName) ? RealtimeValidFor : HistoryValidFor;

    /// <summary>
    /// 给查询类工具结果加上“查询时间 + 时效/有效期”前缀：
    /// 实时状态标明仅查询时刻有效；历史数据标明查询时间与有效期。
    /// </summary>
    public static string FormatToolResult(string toolName, string result, DateTime now)
    {
        if (!IsDataTool(toolName))
            return result;
        var validity = ValidityFor(toolName);
        var validUntil = now.Add(validity);
        string header;
        if (IsRealtimeTool(toolName))
            header = string.Format(CultureInfo.InvariantCulture, AssistantMemoryVocabulary.FreshRealtime, now, validUntil);
        else if (IsMixedTool(toolName))
            header = string.Format(CultureInfo.InvariantCulture, AssistantMemoryVocabulary.FreshMixed, now, validUntil);
        else
            header = string.Format(CultureInfo.InvariantCulture, AssistantMemoryVocabulary.FreshHistory, now, validUntil);
        return header + "\n" + (result ?? "");
    }

    // ──────────────────────────── 内部辅助 ────────────────────────────

    private static int TopicScore(string topic, string question)
    {
        var text = (topic ?? "").Trim();
        if (text.Length == 0)
            return 0;
        if (question.Contains(text, StringComparison.OrdinalIgnoreCase))
            return 3;
        var best = 0;
        for (var index = 0; index + 2 <= text.Length; index++)
        {
            var piece = text.Substring(index, 2);
            if (!char.IsWhiteSpace(piece[0]) && !char.IsWhiteSpace(piece[1])
                && question.Contains(piece, StringComparison.OrdinalIgnoreCase))
                best = Math.Max(best, 2);
        }

        return best;
    }

    private static string NormalizeQuestion(string? question)
    {
        if (string.IsNullOrWhiteSpace(question))
            return "";
        var text = string.Join(' ', question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= MaxQuestionLength ? text : text[..MaxQuestionLength];
    }

    private static string NormalizeDeviceName(string? device)
        => string.IsNullOrWhiteSpace(device) ? "" : device.Trim();

    private string ResolveDevice(string raw, string? selectedDeviceName)
    {
        var device = raw.Trim();
        if (device.Length == 0)
            return "";
        if (AssistantMemoryVocabulary.DeviceThisAliases.Any(alias =>
                string.Equals(alias, device, StringComparison.OrdinalIgnoreCase)))
            return NormalizeDeviceName(selectedDeviceName);
        return device;
    }

    private static string DisplayDevice(string device)
        => string.IsNullOrWhiteSpace(device) ? AssistantMemoryVocabulary.GenericDevice : device.Trim();

    private static string? ParseKind(string raw, string? defaultKind)
    {
        var text = (raw ?? "").Trim();
        if (text.Length == 0 || string.Equals(text, "all", StringComparison.OrdinalIgnoreCase))
            return defaultKind;
        foreach (var (alias, kind) in AssistantMemoryVocabulary.KindAliases)
        {
            if (string.Equals(alias, text, StringComparison.OrdinalIgnoreCase))
                return kind;
        }

        return null;
    }

    private static string NormalizeChartType(string raw)
    {
        var text = (raw ?? "").Trim();
        if (text.Length == 0)
            return "";
        foreach (var (alias, code) in AssistantMemoryVocabulary.ChartTypeAliases)
        {
            if (string.Equals(alias, text, StringComparison.OrdinalIgnoreCase))
                return code;
        }

        return "";
    }

    private static string NormalizeWatchTool(string raw, string topic)
    {
        var tool = (raw ?? "").Trim();
        if (WatchTools.Contains(tool, StringComparer.Ordinal))
            return tool;
        foreach (var (candidate, keywords) in AssistantMemoryVocabulary.WatchTopicRules)
        {
            if (keywords.Any(keyword => topic.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }

        return AssistantMemoryVocabulary.DefaultWatchTool;
    }

    private static bool SupportsPeriod(string tool)
        => tool is not ("list_runtime" or "list_work_orders");

    private static string NormalizeWatchArguments(string raw, string device, string tool)
    {
        var text = (raw ?? "").Trim();
        if (text.Length > 0)
        {
            try
            {
                using var document = JsonDocument.Parse(text);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                    return text;
            }
            catch (JsonException)
            {
            }
        }

        var args = new Dictionary<string, string> { ["device"] = device };
        if (SupportsPeriod(tool))
            args["period"] = AssistantMemoryVocabulary.WatchDefaultPeriod;
        return JsonSerializer.Serialize(args, ReadableJson);
    }

    private static string UserLine(AssistantMemoryEntry entry)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(entry.Metric))
            parts.Add(AssistantMemoryVocabulary.UserMetricText(entry.Metric));
        if (!string.IsNullOrWhiteSpace(entry.ChartType))
            parts.Add(AssistantMemoryVocabulary.UserChartText(entry.ChartType));
        if (!string.IsNullOrWhiteSpace(entry.Content)
            && !parts.Any(part => part.Contains(entry.Content, StringComparison.OrdinalIgnoreCase)))
            parts.Add(entry.Content);
        return string.Join(AssistantMemoryVocabulary.ListSeparator, parts);
    }

    private static string Summary(AssistantMemoryEntry entry)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(entry.Device))
            parts.Add(entry.Device);
        if (!string.IsNullOrWhiteSpace(entry.Metric))
            parts.Add(AssistantMemoryVocabulary.UserMetricText(entry.Metric));
        if (!string.IsNullOrWhiteSpace(entry.ChartType))
            parts.Add(AssistantMemoryVocabulary.UserChartText(entry.ChartType));
        if (entry.Content.Length > 0 && !parts.Any(part => part.Contains(entry.Content, StringComparison.OrdinalIgnoreCase)))
            parts.Add(entry.Content);
        return string.Join(AssistantMemoryVocabulary.ListSeparator, parts);
    }

    private string DescribeListItem(AssistantMemoryEntry entry)
    {
        var label = AssistantMemoryVocabulary.KindLabel(entry.Kind, entry.IsWatch);
        var extra = new List<string>();
        if (entry.IsWatch)
        {
            if (entry.ExpiresAt is DateTime expires)
                extra.Add(AssistantMemoryVocabulary.ExpiryText(expires));
            if (entry.QueryTool.Length > 0)
                extra.Add(AssistantMemoryVocabulary.QueryToolText(entry.QueryTool));
            if (entry.LastUsedAt is DateTime used)
                extra.Add(AssistantMemoryVocabulary.LastUsedText(used));
        }
        else if (entry.Kind == AssistantMemoryKind.ShortTerm)
        {
            if (entry.ExpiresAt is DateTime expires)
                extra.Add(AssistantMemoryVocabulary.ExpiryText(expires));
        }
        else
        {
            if (entry.ObservedAt is DateTime observed)
                extra.Add(AssistantMemoryVocabulary.ObservedText(observed));
            extra.Add(entry.ValidUntil is DateTime valid
                ? AssistantMemoryVocabulary.ExpiryText(valid)
                : AssistantMemoryVocabulary.LongTermValid);
        }

        var content = string.IsNullOrWhiteSpace(entry.Topic)
            ? entry.Content
            : AssistantMemoryVocabulary.SummaryWithTopic(entry.Topic, entry.Content);
        return AssistantMemoryVocabulary.ListItem(
            entry.Id,
            label,
            string.IsNullOrWhiteSpace(entry.Device) ? "" : entry.Device + AssistantMemoryVocabulary.ListSeparator,
            content,
            string.Join(AssistantMemoryVocabulary.ListSeparator, extra));
    }

    private static string Arg(string? json, string name)
    {
        if (string.IsNullOrWhiteSpace(json))
            return "";
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return "";
            if (!document.RootElement.TryGetProperty(name, out var value))
                return "";
            return value.ValueKind switch
            {
                JsonValueKind.String => (value.GetString() ?? "").Trim(),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
                _ => "",
            };
        }
        catch (JsonException)
        {
            return "";
        }
    }
}
