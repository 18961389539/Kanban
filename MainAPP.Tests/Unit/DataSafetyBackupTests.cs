using System.IO;
using System.Text.Json;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MainAPP.Tests.Unit;

/// <summary>
/// 数据安全四件套回归测试：多代版本化备份、完整审计载荷归档、启动自愈、整目录快照。
/// 全部使用临时目录隔离，不触碰真实 %APPDATA%/Kanban。
/// </summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public class DataSafetyBackupTests : IDisposable
{
    private readonly string _tempDir;
    private readonly AppSettings _settings;

    public DataSafetyBackupTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"DataSafetyTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _settings = new AppSettings { ConfigDirectory = _tempDir };
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    // ──────────── 多代版本化备份 ────────────

    [Fact]
    public void AtomicFileWriter_ValidJson_KeepsBakAndVersionedGenerations()
    {
        var path = Path.Combine(_tempDir, "devices.json");
        AtomicFileWriter.Write(path, "[{\"id\":\"v1\"}]");
        AtomicFileWriter.Write(path, "[{\"id\":\"v2\"}]");
        AtomicFileWriter.Write(path, "[{\"id\":\"v3\"}]");

        Assert.Equal("[{\"id\":\"v3\"}]", File.ReadAllText(path));
        Assert.Equal("[{\"id\":\"v2\"}]", File.ReadAllText(path + ".bak"));

        var generations = AtomicFileWriter.EnumerateGenerations(path);
        Assert.Equal(2, generations.Count);
        // 最新在前：最近归档的是 v2，再往前是 v1
        Assert.Equal("[{\"id\":\"v2\"}]", File.ReadAllText(generations[0]));
        Assert.Equal("[{\"id\":\"v1\"}]", File.ReadAllText(generations[1]));
    }

    [Fact]
    public void AtomicFileWriter_CorruptExistingContent_DoesNotOverwriteBakOrArchive()
    {
        var path = Path.Combine(_tempDir, "devices.json");
        File.WriteAllText(path, "[{\"id\":\"good\"}]");
        File.WriteAllText(path + ".bak", "[{\"id\":\"good-bak\"}]");
        File.WriteAllText(path, "{ broken json"); // 模拟半截/损坏文件

        AtomicFileWriter.Write(path, "[{\"id\":\"new\"}]");

        Assert.Equal("[{\"id\":\"new\"}]", File.ReadAllText(path));
        Assert.Equal("[{\"id\":\"good-bak\"}]", File.ReadAllText(path + ".bak")); // 未被损坏内容覆盖
        Assert.Empty(AtomicFileWriter.EnumerateGenerations(path)); // 损坏内容不进历史
    }

    [Fact]
    public void AtomicFileWriter_Generations_PrunedToRecentLimit()
    {
        var path = Path.Combine(_tempDir, "settings.json");
        for (var i = 0; i < 40; i++)
            AtomicFileWriter.Write(path, $"{{\"PollingIntervalMs\":{i}}}");

        var generations = AtomicFileWriter.EnumerateGenerations(path);
        Assert.Equal(30, generations.Count);
        // 保留的应是最新的 30 代（v38 在最前，v9 在最后）
        Assert.Equal("{\"PollingIntervalMs\":38}", File.ReadAllText(generations[0]));
        Assert.Equal("{\"PollingIntervalMs\":9}", File.ReadAllText(generations[^1]));
    }

    [Fact]
    public void AtomicFileWriter_EmptyArrayWrite_SetsAndClearsEmptiedMarker()
    {
        var path = Path.Combine(_tempDir, "devices.json");
        AtomicFileWriter.Write(path, "[{\"id\":\"d1\"}]");
        Assert.False(File.Exists(path + AtomicFileWriter.EmptiedMarkerSuffix));

        AtomicFileWriter.Write(path, "[]");
        Assert.True(File.Exists(path + AtomicFileWriter.EmptiedMarkerSuffix));

        AtomicFileWriter.Write(path, "[{\"id\":\"d2\"}]");
        Assert.False(File.Exists(path + AtomicFileWriter.EmptiedMarkerSuffix));
    }

    // ──────────── 完整审计 ────────────

    [Fact]
    public void AuditPayloadArchive_ArchivesOversizedJson_AndExpandsBack()
    {
        var big = "{\"status\":\"Running\",\"text\":\"" + new string('x', 9000) + "\"}";
        var stored = AuditPayloadArchive.ArchiveIfNeeded(_settings, big);

        Assert.NotNull(stored);
        Assert.True(stored!.Length <= AuditPayloadArchive.InlineLimitChars);
        using var doc = JsonDocument.Parse(stored);
        Assert.True(doc.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(64, doc.RootElement.GetProperty("sha256").GetString()!.Length);
        Assert.Equal(big.Length, doc.RootElement.GetProperty("length").GetInt32());
        Assert.Equal(big, AuditPayloadArchive.Expand(_settings, stored));
    }

    [Fact]
    public void AuditPayloadArchive_SmallJson_ReturnedAsIs()
    {
        const string small = "{\"status\":\"Pending\"}";
        Assert.Equal(small, AuditPayloadArchive.ArchiveIfNeeded(_settings, small));
        Assert.Equal(small, AuditPayloadArchive.Expand(_settings, small));
    }

    [Fact]
    public void AuditPayloadArchive_ExpandRejectsPathTraversal()
    {
        var malicious = "{\"truncated\":true,\"full\":\"audit-full/../../settings.json\",\"sha256\":\"x\",\"preview\":\"{}\"}";
        Assert.Equal(malicious, AuditPayloadArchive.Expand(_settings, malicious));
    }

    // ──────────── 启动自愈 ────────────

    [Fact]
    public void SelfHeal_MissingDevicesJson_RestoresFromVersionedGeneration()
    {
        var devicesPath = _settings.GetFilePath("devices.json");
        AtomicFileWriter.Write(devicesPath, "[{\"id\":\"d1\",\"name\":\"设备1\"}]");
        AtomicFileWriter.Write(devicesPath, "[{\"id\":\"d1\",\"name\":\"设备1\"},{\"id\":\"d2\",\"name\":\"设备2\"}]");
        File.Delete(devicesPath + ".bak");
        File.Delete(devicesPath); // 模拟文件被删除

        var service = new ConfigSelfHealService(_settings);
        var outcome = service.HealDevicesFile();

        Assert.NotNull(outcome);
        Assert.True(outcome!.Restored);
        Assert.Contains("版本历史", outcome.Source);
        Assert.True(File.Exists(devicesPath));
        // 主文件被删除后，能恢复的是最近一次归档的上一版（v1）；写入中的 v2 已随主文件丢失
        Assert.Contains("\"d1\"", File.ReadAllText(devicesPath));
    }

    [Fact]
    public void SelfHeal_EmptyDevicesJsonWithoutIntentMarker_RestoresFromBackup()
    {
        var devicesPath = _settings.GetFilePath("devices.json");
        AtomicFileWriter.Write(devicesPath, "[{\"id\":\"d1\"}]");
        AtomicFileWriter.Write(devicesPath, "[{\"id\":\"d1\"},{\"id\":\"d2\"}]");
        File.WriteAllText(devicesPath, "[]"); // 非原子写入造成的空配置（无 .emptied 标记）

        var service = new ConfigSelfHealService(_settings);
        var outcome = service.HealDevicesFile();

        Assert.NotNull(outcome);
        Assert.True(outcome!.Restored);
        Assert.Contains("\"d1\"", File.ReadAllText(devicesPath));
        Assert.True(Directory.EnumerateFiles(_tempDir, "devices.json.corrupt-*").Any(), "损坏现场应另存为 .corrupt-时间戳");
    }

    [Fact]
    public void SelfHeal_IntentionalEmptyDevicesJson_IsNotRestored()
    {
        var devicesPath = _settings.GetFilePath("devices.json");
        AtomicFileWriter.Write(devicesPath, "[{\"id\":\"d1\"}]");
        AtomicFileWriter.Write(devicesPath, "[]"); // 经原子写入的主动清空（写入 .emptied 标记）

        var service = new ConfigSelfHealService(_settings);
        var outcome = service.HealDevicesFile();

        Assert.Null(outcome);
        Assert.Equal("[]", File.ReadAllText(devicesPath));
    }

    [Fact]
    public void SelfHeal_CorruptDevicesJson_RestoresFromBak()
    {
        var devicesPath = _settings.GetFilePath("devices.json");
        File.WriteAllText(devicesPath + ".bak", "[{\"id\":\"from-bak\"}]");
        File.WriteAllText(devicesPath, "{ not json");

        var service = new ConfigSelfHealService(_settings);
        var outcome = service.HealDevicesFile();

        Assert.NotNull(outcome);
        Assert.True(outcome!.Restored);
        Assert.Equal(".bak", outcome.Source);
        Assert.Equal("[{\"id\":\"from-bak\"}]", File.ReadAllText(devicesPath));
    }

    [Fact]
    public void SelfHeal_CorruptSettingsJson_RestoresFromGeneration()
    {
        var settingsPath = _settings.GetFilePath("settings.json");
        AtomicFileWriter.Write(settingsPath, "{\"PollingIntervalMs\":200}");
        AtomicFileWriter.Write(settingsPath, "{\"PollingIntervalMs\":300}");
        File.WriteAllText(settingsPath, "{\"PollingIntervalMs\":"); // 半截 JSON

        var service = new ConfigSelfHealService(_settings);
        var outcome = service.HealSettingsFile();

        Assert.NotNull(outcome);
        Assert.True(outcome!.Restored);
        Assert.Equal("{\"PollingIntervalMs\":200}", File.ReadAllText(settingsPath));
    }

    [Fact]
    public void SelfHeal_NoBackupAvailable_ReturnsNullAndLeavesFileUntouched()
    {
        var devicesPath = _settings.GetFilePath("devices.json");
        File.WriteAllText(devicesPath, "{ broken");

        var service = new ConfigSelfHealService(_settings);
        Assert.Null(service.HealDevicesFile());
        Assert.Equal("{ broken", File.ReadAllText(devicesPath));
    }

    // ──────────── 整目录快照 ────────────

    [Fact]
    public void BackupService_CreateSnapshot_CopiesConfigAndSqliteWithManifest()
    {
        // 准备配置与一个真实 SQLite 库
        File.WriteAllText(_settings.GetFilePath("devices.json"), "[{\"id\":\"d1\",\"name\":\"设备1\"}]");
        File.WriteAllText(_settings.GetFilePath("settings.json"), "{\"PollingIntervalMs\":200}");
        var dbPath = _settings.GetFilePath("production_logs.db");
        using (var connection = new SqliteConnection($"Data Source={dbPath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE T(Id INTEGER PRIMARY KEY, Name TEXT); INSERT INTO T(Name) VALUES('a');";
            command.ExecuteNonQuery();
        }

        // 底层在线备份 API 自检（失败时异常直接暴露，便于定位快照缺库原因）
        var directCopy = Path.Combine(_tempDir, "direct-copy.db");
        Assert.True(DatabaseProvider.BackupDatabaseFile(dbPath, directCopy));
        Assert.True(File.Exists(directCopy));

        var service = new ConfigBackupService(_settings, new DatabaseProvider(_settings), NullLogger<ConfigBackupService>.Instance);
        var snapshotDir = service.CreateSnapshotNow("test");

        Assert.NotNull(snapshotDir);
        Assert.True(File.Exists(Path.Combine(snapshotDir!, "Config", "devices.json")));
        Assert.True(File.Exists(Path.Combine(snapshotDir!, "Config", "settings.json")));
        Assert.True(File.Exists(Path.Combine(snapshotDir!, "Databases", "production_logs.db")));

        var manifestPath = Path.Combine(snapshotDir!, "manifest.json");
        Assert.True(File.Exists(manifestPath));
        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var files = manifest.RootElement.GetProperty("files").EnumerateArray().ToList();
        Assert.Contains(files, f => f.GetProperty("path").GetString() == "Config/devices.json");
        Assert.Contains(files, f => f.GetProperty("path").GetString() == "Databases/production_logs.db");
        Assert.All(files, f => Assert.Equal(64, f.GetProperty("sha256").GetString()!.Length));

        // 快照里的数据库副本应可独立打开且数据完整
        using var copied = new SqliteConnection($"Data Source={Path.Combine(snapshotDir!, "Databases", "production_logs.db")};Mode=ReadOnly");
        copied.Open();
        using var count = copied.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM T";
        Assert.Equal(1L, Convert.ToInt64(count.ExecuteScalar()));
    }

    [Fact]
    public void BackupService_CreateSnapshot_IncludesAiDirectory()
    {
        var aiDir = Path.Combine(_tempDir, "AI");
        Directory.CreateDirectory(Path.Combine(aiDir, "documents"));
        File.WriteAllText(Path.Combine(aiDir, "documents", "note.txt"), "知识库文档");
        File.WriteAllText(Path.Combine(aiDir, "knowledge.db-wal"), "wal-should-be-skipped");
        var knowledgeDb = Path.Combine(aiDir, "knowledge.db");
        using (var connection = new SqliteConnection($"Data Source={knowledgeDb}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Docs(Id INTEGER PRIMARY KEY, Title TEXT); INSERT INTO Docs(Title) VALUES('手册');";
            command.ExecuteNonQuery();
        }

        var service = new ConfigBackupService(_settings, new DatabaseProvider(_settings), NullLogger<ConfigBackupService>.Instance);
        var snapshotDir = service.CreateSnapshotNow("test");

        Assert.NotNull(snapshotDir);
        Assert.Equal("知识库文档", File.ReadAllText(Path.Combine(snapshotDir!, "AI", "documents", "note.txt")));
        Assert.True(File.Exists(Path.Combine(snapshotDir!, "AI", "knowledge.db")));
        Assert.False(File.Exists(Path.Combine(snapshotDir!, "AI", "knowledge.db-wal")));

        // 快照里的 AI SQLite 库应是通过在线备份得到的可独立打开的完整副本
        using var copied = new SqliteConnection($"Data Source={Path.Combine(snapshotDir!, "AI", "knowledge.db")};Mode=ReadOnly;Pooling=False");
        copied.Open();
        using var count = copied.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM Docs";
        Assert.Equal(1L, Convert.ToInt64(count.ExecuteScalar()));

        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(snapshotDir!, "manifest.json")));
        var files = manifest.RootElement.GetProperty("files").EnumerateArray().ToList();
        Assert.Contains(files, f => f.GetProperty("path").GetString() == "AI/knowledge.db");
        Assert.Contains(files, f => f.GetProperty("path").GetString() == "AI/documents/note.txt");
        Assert.DoesNotContain(files, f => f.GetProperty("path").GetString() == "AI/knowledge.db-wal");
    }

    [Fact]
    public void SelfHeal_NoLocalBackups_RestoresFromLatestSnapshot()
    {
        File.WriteAllText(_settings.GetFilePath("devices.json"), "[{\"id\":\"snap-1\"}]");
        var backup = new ConfigBackupService(_settings, new DatabaseProvider(_settings), NullLogger<ConfigBackupService>.Instance);
        Assert.NotNull(backup.CreateSnapshotNow("test"));

        // 删除主文件与本地所有备份来源，只留整目录快照
        var devicesPath = _settings.GetFilePath("devices.json");
        File.Delete(devicesPath);
        File.Delete(devicesPath + ".bak");
        var generationDir = AtomicFileWriter.GetGenerationDirectory(devicesPath);
        if (Directory.Exists(generationDir)) Directory.Delete(generationDir, recursive: true);

        var outcome = new ConfigSelfHealService(_settings).HealDevicesFile();

        Assert.NotNull(outcome);
        Assert.True(outcome!.Restored);
        Assert.Contains("整目录快照", outcome.Source);
        Assert.Equal("[{\"id\":\"snap-1\"}]", File.ReadAllText(devicesPath));
    }
}
