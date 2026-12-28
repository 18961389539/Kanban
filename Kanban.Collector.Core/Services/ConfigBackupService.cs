using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Kanban.Collector.Core.Data;
using Microsoft.Extensions.Logging;

namespace Kanban.Collector.Core.Services;

/// <summary>
/// 整目录定时快照：把配置目录下的 JSON 配置 + 全部 SQLite 数据库（用 SQLite 在线备份 API，
/// WAL 模式下也得到一致快照）+ Config/AI/ 知识库与维修经验目录复制到独立目录
/// {数据根}/Snapshots/{yyyyMMdd-HHmmss-fff}/（AI 目录位于快照根 AI/ 下，其中 SQLite 库同样走在线备份），
/// 并生成 manifest.json（每个文件的大小与 SHA256，便于校验完整性）。
/// - 调度：启动后约 15 秒做一次基线快照，之后按间隔（默认 240 分钟，环境变量
///   KANBAN_BACKUP_INTERVAL_MINUTES 可调）重复。
/// - 保留：最近 <see cref="MaxSnapshots"/> 份 + 30 天内每天最新一份，更早的自动清理。
/// - 快照目录位于 Config 之外（生产环境为 %APPDATA%/Kanban/Snapshots），
///   即使 Config 目录被误删也能从快照恢复（配合 ConfigSelfHealService 启动自愈）。
/// </summary>
public sealed class ConfigBackupService : IDisposable
{
    public const string SnapshotsFolderName = "Snapshots";
    public const string ConfigFolderName = "Config";
    public const string DatabasesFolderName = "Databases";
    /// <summary>AI 知识库/维修经验目录（位于配置目录下，快照中同名复制到快照根）。</summary>
    public const string AiFolderName = "AI";
    public const string ManifestFileName = "manifest.json";
    public const string IntervalEnvVar = "KANBAN_BACKUP_INTERVAL_MINUTES";
    private const int DefaultIntervalMinutes = 240;
    private const int StartupDelaySeconds = 15;
    /// <summary>至少保留的最近快照份数。</summary>
    public const int MaxSnapshots = 24;
    /// <summary>按天保留窗口：窗口内每天至少保留最新一份。</summary>
    private const int DailySnapshotKeepDays = 30;

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly AppSettings _settings;
    private readonly ILogger<ConfigBackupService> _logger;
    private readonly object _lifecycleLock = new();
    private readonly SemaphoreSlim _snapshotGate = new(1, 1);
    private CancellationTokenSource? _cancellation;
    private Task? _worker;

    public ConfigBackupService(AppSettings settings, DatabaseProvider databaseProvider, ILogger<ConfigBackupService> logger)
    {
        _settings = settings;
        _ = databaseProvider; // 保留依赖：确保快照服务与数据库提供者同一生命周期（便于测试替换/诊断）
        _logger = logger;
    }

    /// <summary>
    /// 快照根目录：生产环境为 {DataRoot}/Snapshots（与 Config 同级，Config 被删也不受影响）；
    /// ConfigDirectory 为绝对路径（测试隔离场景）时退化为 {ConfigDirectory}/Snapshots。
    /// </summary>
    public static string GetSnapshotRoot(AppSettings settings)
    {
        if (Path.IsPathRooted(settings.ConfigDirectory))
            return Path.Combine(settings.ConfigDirectory, SnapshotsFolderName);
        return Path.Combine(AppSettings.DataRoot, SnapshotsFolderName);
    }

    /// <summary>按名称倒序（最新在前）枚举快照目录。</summary>
    public static IReadOnlyList<string> EnumerateSnapshots(AppSettings settings)
    {
        var root = GetSnapshotRoot(settings);
        if (!Directory.Exists(root)) return [];
        try
        {
            return Directory.EnumerateDirectories(root)
                .OrderByDescending(dir => Path.GetFileName(dir), StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(ex, "枚举快照目录失败 {Root}", root);
            return [];
        }
    }

    /// <summary>按时间倒序查找各快照中指定配置文件的副本（供启动自愈使用）。</summary>
    public static IReadOnlyList<string> EnumerateSnapshotConfigFiles(AppSettings settings, string fileName)
    {
        var results = new List<string>();
        foreach (var snapshot in EnumerateSnapshots(settings))
        {
            var candidate = Path.Combine(snapshot, ConfigFolderName, fileName);
            if (File.Exists(candidate)) results.Add(candidate);
        }
        return results;
    }

    /// <summary>快照间隔（分钟）：环境变量 KANBAN_BACKUP_INTERVAL_MINUTES，合法范围 1~1440，非法回落 240。</summary>
    public static int ResolveIntervalMinutes()
    {
        var raw = Environment.GetEnvironmentVariable(IntervalEnvVar);
        if (int.TryParse(raw, out var minutes) && minutes >= 1 && minutes <= 1440)
            return minutes;
        return DefaultIntervalMinutes;
    }

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (_worker != null) return;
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

        if (worker != null)
        {
            try { await worker.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (TimeoutException) { _logger.LogWarning("定时快照服务停止超时"); }
        }

        lock (_lifecycleLock)
        {
            _cancellation?.Dispose();
            _cancellation = null;
        }
    }

    public void Dispose() => StopAsync().GetAwaiter().GetResult();

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            // 启动后延迟做一次基线快照，避开启动高峰（PLC 连接/迁移/首次查询）
            await Task.Delay(TimeSpan.FromSeconds(StartupDelaySeconds), cancellationToken).ConfigureAwait(false);
            TryCreateSnapshot("startup");

            var interval = TimeSpan.FromMinutes(ResolveIntervalMinutes());
            using var timer = new PeriodicTimer(interval);
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                TryCreateSnapshot("scheduled");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "定时快照服务异常退出");
        }
    }

    private void TryCreateSnapshot(string trigger)
    {
        try
        {
            CreateSnapshotNow(trigger);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "创建整目录快照失败（{Trigger}，不影响主流程）", trigger);
        }
    }

    /// <summary>
    /// 立即创建一份整目录快照并返回快照目录；失败返回 null（异常已记录）。
    /// 可被定时任务、测试或运维手动调用。
    /// </summary>
    public string? CreateSnapshotNow(string trigger = "manual")
    {
        _snapshotGate.Wait();
        string? snapshotDirectory = null;
        try
        {
            var root = GetSnapshotRoot(_settings);
            Directory.CreateDirectory(root);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            snapshotDirectory = Path.Combine(root, stamp);
            if (Directory.Exists(snapshotDirectory))
                snapshotDirectory = Path.Combine(root, $"{stamp}_{Guid.NewGuid():N}"[..28]);
            Directory.CreateDirectory(snapshotDirectory);

            var files = new List<SnapshotFileEntry>();

            // 1) 配置 JSON（配置目录顶层 *.json，不递归 backups/Snapshots）
            var configDirectory = _settings.GetFilePath(string.Empty);
            if (Directory.Exists(configDirectory))
            {
                var configTarget = Path.Combine(snapshotDirectory, ConfigFolderName);
                Directory.CreateDirectory(configTarget);
                foreach (var source in Directory.EnumerateFiles(configDirectory, "*.json", SearchOption.TopDirectoryOnly))
                {
                    var fileName = Path.GetFileName(source);
                    var destination = Path.Combine(configTarget, fileName);
                    File.Copy(source, destination, overwrite: true);
                    files.Add(BuildEntry($"{ConfigFolderName}/{fileName}", destination));
                }
            }

            // 2) 全部 SQLite 数据库（在线备份 API）
            var databaseTarget = Path.Combine(snapshotDirectory, DatabasesFolderName);
            Directory.CreateDirectory(databaseTarget);
            foreach (var dbFileName in DatabaseProvider.HistoryDatabaseFiles)
            {
                var source = _settings.GetFilePath(dbFileName);
                if (!File.Exists(source)) continue;
                var destination = Path.Combine(databaseTarget, dbFileName);
                try
                {
                    if (DatabaseProvider.BackupDatabaseFile(source, destination))
                        files.Add(BuildEntry($"{DatabasesFolderName}/{dbFileName}", destination));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "快照数据库 {Database} 失败，继续其余文件", dbFileName);
                    try { if (File.Exists(destination)) File.Delete(destination); } catch { }
                }
            }

            // 3) AI 知识库与维修经验（Config/AI/ 整目录递归：SQLite 库走在线备份，其余文档/索引原样复制）
            var aiSourceDirectory = _settings.GetFilePath(AiFolderName);
            if (Directory.Exists(aiSourceDirectory))
            {
                var aiTarget = Path.Combine(snapshotDirectory, AiFolderName);
                Directory.CreateDirectory(aiTarget);
                foreach (var source in Directory.EnumerateFiles(aiSourceDirectory, "*", SearchOption.AllDirectories))
                {
                    var fileName = Path.GetFileName(source);
                    if (IsSqliteSidecarFile(fileName)) continue;
                    var relative = Path.GetRelativePath(aiSourceDirectory, source);
                    var destination = Path.Combine(aiTarget, relative);
                    var destinationDirectory = Path.GetDirectoryName(destination);
                    if (!string.IsNullOrEmpty(destinationDirectory)) Directory.CreateDirectory(destinationDirectory);
                    var manifestPath = $"{AiFolderName}/{relative.Replace('\\', '/')}";
                    try
                    {
                        if (IsSqliteDatabaseFile(fileName))
                        {
                            if (DatabaseProvider.BackupDatabaseFile(source, destination))
                                files.Add(BuildEntry(manifestPath, destination));
                        }
                        else
                        {
                            File.Copy(source, destination, overwrite: true);
                            files.Add(BuildEntry(manifestPath, destination));
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "快照 AI 文件 {File} 失败，继续其余文件", manifestPath);
                        try { if (File.Exists(destination)) File.Delete(destination); } catch { }
                    }
                }
            }

            // 4) 清单（大小 + SHA256，可校验快照是否完整）
            var manifest = new SnapshotManifest
            {
                CreatedAt = DateTime.Now,
                Trigger = trigger,
                Snapshot = Path.GetFileName(snapshotDirectory),
                Files = files,
            };
            File.WriteAllText(
                Path.Combine(snapshotDirectory, ManifestFileName),
                JsonSerializer.Serialize(manifest, ManifestJsonOptions));

            PruneSnapshots(root);
            _logger.LogInformation("整目录快照完成：{Directory}（{Count} 个文件，触发={Trigger}）",
                snapshotDirectory, files.Count, trigger);
            return snapshotDirectory;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "创建整目录快照失败（触发={Trigger}）", trigger);
            if (snapshotDirectory is not null && Directory.Exists(snapshotDirectory))
            {
                try { Directory.Delete(snapshotDirectory, recursive: true); } catch { }
            }
            return null;
        }
        finally
        {
            _snapshotGate.Release();
        }
    }

    private static bool IsSqliteSidecarFile(string fileName)
        => fileName.EndsWith("-wal", StringComparison.OrdinalIgnoreCase)
           || fileName.EndsWith("-shm", StringComparison.OrdinalIgnoreCase)
           || fileName.EndsWith("-journal", StringComparison.OrdinalIgnoreCase);

    private static bool IsSqliteDatabaseFile(string fileName)
        => fileName.EndsWith(".db", StringComparison.OrdinalIgnoreCase)
           || fileName.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase)
           || fileName.EndsWith(".sqlite3", StringComparison.OrdinalIgnoreCase);

    private static SnapshotFileEntry BuildEntry(string relativePath, string filePath)
    {
        var info = new FileInfo(filePath);
        // 允许共享读写/删除：数据库副本可能仍被 SQLite 连接池短暂持有句柄
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var sha256 = Convert.ToHexString(SHA256.HashData(stream));
        return new SnapshotFileEntry { Path = relativePath, Size = info.Length, Sha256 = sha256 };
    }

    /// <summary>保留最近 N 份 + 30 天内每天最新一份，其余删除。</summary>
    private void PruneSnapshots(string root)
    {
        try
        {
            var directories = Directory.EnumerateDirectories(root)
                .Select(dir => new DirectoryInfo(dir))
                .OrderByDescending(dir => dir.Name, StringComparer.Ordinal)
                .ToList();
            var cutoff = DateTime.Now.Date.AddDays(-DailySnapshotKeepDays);
            var keptDays = new HashSet<string>(StringComparer.Ordinal);
            var keep = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < directories.Count; i++)
            {
                var dir = directories[i];
                var day = dir.Name.Length >= 8 ? dir.Name[..8] : string.Empty;
                var inDailyWindow = dir.LastWriteTime >= cutoff;
                if (i < MaxSnapshots)
                {
                    keep.Add(dir.Name);
                    if (inDailyWindow) keptDays.Add(day);
                    continue;
                }
                if (inDailyWindow && keptDays.Add(day))
                    keep.Add(dir.Name);
            }

            foreach (var dir in directories)
            {
                if (keep.Contains(dir.Name)) continue;
                try
                {
                    dir.Delete(recursive: true);
                    _logger.LogInformation("已清理过期快照 {Directory}", dir.FullName);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.LogWarning(ex, "清理过期快照失败 {Directory}", dir.FullName);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "清理过期快照失败 {Root}", root);
        }
    }
}

/// <summary>快照清单：创建时间、触发方式与每个文件的大小/SHA256。</summary>
public sealed class SnapshotManifest
{
    public DateTime CreatedAt { get; set; }
    public string Trigger { get; set; } = string.Empty;
    public string Snapshot { get; set; } = string.Empty;
    public List<SnapshotFileEntry> Files { get; set; } = [];
}

/// <summary>快照内单个文件的校验信息。</summary>
public sealed class SnapshotFileEntry
{
    public string Path { get; set; } = string.Empty;
    public long Size { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}
