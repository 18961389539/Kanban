using System.Text.Json;
using Kanban.Collector.Core.Localization;
using Serilog;

namespace Kanban.Collector.Core.Services;

/// <summary>一次配置自愈的结果（Restored=false 表示找到候选但恢复失败）。</summary>
public sealed record ConfigSelfHealOutcome(bool Restored, string FileName, string? Source, string? Message);

/// <summary>
/// 启动自愈：配置文件缺失、损坏或异常清空时，自动从备份恢复，并留下审计记录。
/// 候选来源按新鲜度依次为：
///   1) 同目录 .bak（上一版）
///   2) 版本化历史 Config/backups/{文件名}/*.bak（新 → 旧）
///   3) 整目录快照 Snapshots/{时间戳}/Config/{文件名}（新 → 旧）
/// 判定规则：
///   - settings.json：必须可解析为 JSON 对象且含关键字段 PollingIntervalMs；缺失视为首次运行不恢复。
///   - devices.json / recipes.json：必须是合法 JSON 数组且非空；缺失视为被删除 → 尝试恢复。
///     空数组（[]）若存在比主文件更新的 .emptied 标记（经原子写入的主动清空）则视为合法空配置，不恢复。
/// 损坏的当前文件会先另存为 {文件名}.corrupt-{时间戳} 供事后分析，再以临时文件替换方式落盘。
/// </summary>
public sealed class ConfigSelfHealService(AppSettings settings)
{
    public const string DevicesFileName = "devices.json";
    public const string RecipesFileName = "recipes.json";
    public const string SettingsFileName = "settings.json";

    private readonly AppSettings _settings = settings;

    /// <summary>启动时检查并自愈 settings.json（缺失不恢复，仅损坏时恢复）。</summary>
    public ConfigSelfHealOutcome? HealSettingsFile()
        => HealIfNeeded(SettingsFileName, IsValidSettingsJson, restoreWhenMissing: false, isEmptyConfig: null);

    /// <summary>启动时检查并自愈 devices.json（缺失/损坏/非主动清空的空数组均可从备份恢复）。</summary>
    public ConfigSelfHealOutcome? HealDevicesFile()
        => HealIfNeeded(DevicesFileName, IsValidNonEmptyArray, restoreWhenMissing: true, isEmptyConfig: IsActiveEmptyArray);

    /// <summary>启动时检查并自愈 recipes.json（同 devices.json 规则）。</summary>
    public ConfigSelfHealOutcome? HealRecipesFile()
        => HealIfNeeded(RecipesFileName, IsValidNonEmptyArray, restoreWhenMissing: true, isEmptyConfig: IsActiveEmptyArray);

    /// <summary>
    /// 通用自愈入口。<paramref name="isValid"/> 判断内容是否为可用配置；
    /// <paramref name="isEmptyConfig"/> 返回 true 表示该内容是被主动保存的空配置（视为合法，不恢复）。
    /// 返回 null 表示无需自愈（或没有可用备份，保持原状交由上层既有流程处理）。
    /// </summary>
    public ConfigSelfHealOutcome? HealIfNeeded(
        string fileName,
        Func<string, bool> isValid,
        bool restoreWhenMissing,
        Func<string, string, bool>? isEmptyConfig)
    {
        var path = _settings.GetFilePath(fileName);
        var exists = File.Exists(path);
        string? existing = null;
        if (exists)
        {
            try { existing = File.ReadAllText(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "读取配置文件 {Path} 失败，尝试从备份自愈", path);
            }
        }

        bool needsHeal;
        if (!exists)
        {
            needsHeal = restoreWhenMissing;
        }
        else
        {
            var content = existing ?? string.Empty;
            var valid = isValid(content);
            if (!valid && isEmptyConfig is not null && isEmptyConfig(content, path))
                valid = true; // 主动保存的空配置：合法，不恢复
            needsHeal = !valid;
        }
        if (!needsHeal) return null;

        foreach (var candidate in EnumerateCandidates(fileName, path))
        {
            string content;
            try { content = File.ReadAllText(candidate); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "读取备份候选 {Candidate} 失败，尝试下一个", candidate);
                continue;
            }
            if (!isValid(content)) continue;
            return Restore(fileName, path, exists, candidate, content);
        }

        if (exists)
            Log.Warning("配置文件 {Path} 损坏且未找到可用备份，保持原状交由既有流程处理", path);
        return null;
    }

    private IEnumerable<string> EnumerateCandidates(string fileName, string path)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var bak = path + ".bak";
        if (File.Exists(bak) && seen.Add(bak)) yield return bak;

        foreach (var generation in AtomicFileWriter.EnumerateGenerations(path))
        {
            if (seen.Add(generation)) yield return generation;
        }

        foreach (var snapshotFile in ConfigBackupService.EnumerateSnapshotConfigFiles(_settings, fileName))
        {
            if (seen.Add(snapshotFile)) yield return snapshotFile;
        }
    }

    private ConfigSelfHealOutcome Restore(string fileName, string path, bool exists, string source, string content)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            if (exists)
            {
                // 保留损坏现场供事后分析（不覆盖已有同名现场文件）
                var corruptPath = $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
                try { File.Copy(path, corruptPath, overwrite: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warning(ex, "备份损坏配置 {Path} → {Corrupt} 失败，继续恢复", path, corruptPath);
                }
            }

            var tempPath = path + "." + Path.GetRandomFileName() + ".tmp";
            File.WriteAllText(tempPath, content);
            File.Move(tempPath, path, overwrite: true);

            var sourceLabel = DescribeSource(path, source);
            var message = ServerText.Format(
                "Sv_ConfigSelfHealed",
                "配置文件 {0} {1}，已自动从备份恢复（来源：{2}）。",
                fileName,
                exists ? "损坏" : "缺失",
                sourceLabel);
            Log.Warning("配置自愈：{Message}（原始来源 {Source}）", message, source);
            AuditLog.Record(
                "Config.SelfHeal",
                "Config",
                fileName,
                succeeded: true,
                detail: message,
                before: new { file = fileName, state = exists ? "corrupt" : "missing" },
                after: new { file = fileName, restoredFrom = sourceLabel });
            return new ConfigSelfHealOutcome(true, fileName, sourceLabel, message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Error(ex, "配置自愈恢复 {File} 失败（来源 {Source}）", fileName, source);
            var message = ServerText.Format(
                "Sv_ConfigSelfHealFailed",
                "配置文件 {0} 损坏且自动恢复失败（{1}），请手动从备份恢复。",
                fileName,
                ex.Message);
            AuditLog.Record("Config.SelfHeal", "Config", fileName, succeeded: false, detail: message);
            return new ConfigSelfHealOutcome(false, fileName, source, message);
        }
    }

    private static string DescribeSource(string path, string source)
    {
        if (string.Equals(source, path + ".bak", StringComparison.OrdinalIgnoreCase))
            return ".bak";
        var generationDirectory = AtomicFileWriter.GetGenerationDirectory(path);
        if (source.StartsWith(generationDirectory, StringComparison.OrdinalIgnoreCase))
            return $"版本历史 {Path.GetFileName(source)}";
        if (source.Contains(Path.DirectorySeparatorChar + ConfigBackupService.SnapshotsFolderName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || source.StartsWith(ConfigBackupService.SnapshotsFolderName, StringComparison.OrdinalIgnoreCase))
        {
            // {Snapshots}/{时间戳}/Config/{文件名} → 取时间戳目录名
            var snapshotDirectory = Path.GetDirectoryName(Path.GetDirectoryName(source));
            return $"整目录快照 {Path.GetFileName(snapshotDirectory)}";
        }
        return source;
    }

    /// <summary>settings.json：JSON 对象且含关键字段 PollingIntervalMs（排除空对象/半截文件）。</summary>
    private static bool IsValidSettingsJson(string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return false;
        try
        {
            using var document = JsonDocument.Parse(content);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("PollingIntervalMs", out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>devices.json / recipes.json：合法 JSON 数组且至少有一条记录。</summary>
    private static bool IsValidNonEmptyArray(string content)
    {
        if (string.IsNullOrWhiteSpace(content)) return false;
        try
        {
            using var document = JsonDocument.Parse(content);
            return document.RootElement.ValueKind == JsonValueKind.Array
                && document.RootElement.GetArrayLength() > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>空数组且存在不早于主文件修改时间的 .emptied 标记 → 主动清空，视为合法。</summary>
    private static bool IsActiveEmptyArray(string content, string path)
    {
        if (content.Trim() != "[]") return false;
        var markerTime = AtomicFileWriter.ReadEmptiedMarkerTime(path);
        if (markerTime is null) return false;
        try
        {
            var mainTime = File.GetLastWriteTime(path);
            // 允许 2 秒文件系统时间粒度误差
            return markerTime.Value >= mainTime.AddSeconds(-2);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
