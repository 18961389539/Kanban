using System.Text.Json;
using Serilog;

namespace Kanban.Collector.Core.Services;

/// <summary>
/// 配置文件原子写入。先写临时文件再替换目标，并保留上一版 .bak 与多代版本化历史
/// （Config/backups/{文件名}/{时间戳}.bak，按最近 N 代 + 每天最新一份保留）。
/// devices.json、settings.json、baselines.json、users.json、recipes.json 共用。
/// - 现有内容为空或非法 JSON 时不归档：避免用损坏内容冲掉最后一个可用的 .bak / 历史版本。
/// - 写入空数组（[]）且原内容为非空数组时，记录 .emptied 标记：区分"用户主动清空"与"数据丢失"，
///   启动自愈据此决定是否恢复（见 ConfigSelfHealService）。
/// </summary>
public static class AtomicFileWriter
{
    /// <summary>版本化历史目录名（位于配置文件所在目录下）。</summary>
    public const string BackupsFolderName = "backups";
    /// <summary>标记文件后缀：表示当前空数组内容是经原子写入主动保存的。</summary>
    public const string EmptiedMarkerSuffix = ".emptied";
    /// <summary>至少保留的最近版本数。</summary>
    private const int MaxGenerations = 30;
    /// <summary>按天保留窗口：窗口内每天至少保留最新一份。</summary>
    private const int DailyGenerationKeepDays = 30;

    private static readonly Dictionary<string, object> s_pathLocks = new();
    private static readonly object s_pathLocksLock = new();

    public static void Write(string path, string content)
    {
        object? pathLock;
        lock (s_pathLocksLock)
        {
            if (!s_pathLocks.TryGetValue(path, out pathLock))
            {
                pathLock = new object();
                s_pathLocks[path] = pathLock;
            }
        }

        lock (pathLock!)
        {
            string? existing = null;
            if (File.Exists(path))
            {
                try { existing = File.ReadAllText(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warning(ex, "读取现有配置 {Path} 失败，跳过备份直接写入", path);
                }

                if (existing is not null)
                {
                    if (IsArchivable(path, existing))
                    {
                        try
                        {
                            File.Copy(path, path + ".bak", overwrite: true);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            Log.Warning(ex, "备份文件 {Path} → .bak 失败，继续主写入", path);
                        }

                        ArchiveGeneration(path, existing);
                    }
                    else
                    {
                        // 现有文件已损坏（空文件/半截 JSON）：保留原 .bak 与历史版本不被覆盖
                        Log.Warning("跳过归档损坏的配置文件 {Path}（保留现有 .bak 与历史版本）", path);
                    }
                }
            }

            var tempPath = path + "." + Path.GetRandomFileName() + ".tmp";
            try
            {
                File.WriteAllText(tempPath, content);
                File.Move(tempPath, path, overwrite: true);
                UpdateEmptiedMarker(path, existing, content);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "原子写入 {Path} 失败", path);
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch { /* 清理失败时等待下次写入覆盖 */ }
                throw;
            }
        }
    }

    /// <summary>版本化历史目录：{配置目录}/backups/{文件名}/。</summary>
    public static string GetGenerationDirectory(string path)
        => Path.Combine(Path.GetDirectoryName(path) ?? ".", BackupsFolderName, Path.GetFileName(path));

    /// <summary>按时间倒序（最新在前）枚举版本化历史文件路径。</summary>
    public static IReadOnlyList<string> EnumerateGenerations(string path)
    {
        var directory = GetGenerationDirectory(path);
        if (!Directory.Exists(directory)) return [];
        try
        {
            return Directory.EnumerateFiles(directory, "*.bak")
                .OrderByDescending(file => Path.GetFileName(file), StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "枚举版本化备份失败 {Directory}", directory);
            return [];
        }
    }

    /// <summary>读取主动清空标记的时间；无标记返回 null。</summary>
    public static DateTime? ReadEmptiedMarkerTime(string path)
    {
        var marker = path + EmptiedMarkerSuffix;
        try
        {
            return File.Exists(marker) ? File.GetLastWriteTime(marker) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsArchivable(string path, string existing)
    {
        if (string.IsNullOrWhiteSpace(existing)) return false;
        if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            using var _ = JsonDocument.Parse(existing);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static void ArchiveGeneration(string path, string existing)
    {
        try
        {
            var directory = GetGenerationDirectory(path);
            Directory.CreateDirectory(directory);
            var name = $"{DateTime.Now:yyyyMMdd-HHmmss-fff}_{Guid.NewGuid():N}.bak";
            File.WriteAllText(Path.Combine(directory, name), existing);
            PruneGenerations(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warning(ex, "写入版本化备份失败 {Path}（不影响主写入）", path);
        }
    }

    private static void PruneGenerations(string directory)
    {
        var files = Directory.EnumerateFiles(directory, "*.bak")
            .Select(file => new FileInfo(file))
            .OrderByDescending(file => file.Name, StringComparer.Ordinal)
            .ToList();
        if (files.Count == 0) return;

        var cutoff = DateTime.Now.Date.AddDays(-DailyGenerationKeepDays);
        var keptDays = new HashSet<string>(StringComparer.Ordinal);
        var keep = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            var day = file.Name.Length >= 8 ? file.Name[..8] : string.Empty;
            var inDailyWindow = file.LastWriteTime >= cutoff;
            if (i < MaxGenerations)
            {
                keep.Add(file.Name);
                if (inDailyWindow) keptDays.Add(day);
                continue;
            }
            // 超出最近 N 代：窗口内每天保留最新的一份
            if (inDailyWindow && keptDays.Add(day))
                keep.Add(file.Name);
        }

        foreach (var file in files)
        {
            if (keep.Contains(file.Name)) continue;
            try { file.Delete(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "清理过期版本化备份失败 {File}", file.FullName);
            }
        }
    }

    /// <summary>
    /// 维护 .emptied 标记：新内容为 "[]" 且旧内容为非空数组时写入标记（主动清空）；
    /// 新内容非空数组时删除标记（恢复正常数据）。
    /// </summary>
    private static void UpdateEmptiedMarker(string path, string? existing, string content)
    {
        if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return;
        var marker = path + EmptiedMarkerSuffix;
        try
        {
            var newIsEmptyArray = IsEmptyJsonArray(content);
            var oldWasNonEmptyArray = existing is not null && IsNonEmptyJsonArray(existing);
            if (newIsEmptyArray && oldWasNonEmptyArray)
            {
                File.WriteAllText(marker, DateTime.Now.ToString("O"));
            }
            else if (!newIsEmptyArray && File.Exists(marker))
            {
                File.Delete(marker);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "更新清空标记失败 {Path}", marker);
        }
    }

    private static bool IsEmptyJsonArray(string content)
    {
        var trimmed = content.Trim();
        return trimmed == "[]";
    }

    private static bool IsNonEmptyJsonArray(string content)
    {
        try
        {
            using var doc = JsonDocument.Parse(content);
            return doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
