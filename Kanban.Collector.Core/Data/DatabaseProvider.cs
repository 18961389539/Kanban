using System.IO;
using System.Linq;
using Kanban.Collector.Core.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Serilog;
using System.Data.Common;
using Kanban.Collector.Core.Localization;

namespace Kanban.Collector.Core.Data;

/// <summary>
/// 数据库提供者：为各历史领域分别创建独立数据库的 DbContext。
/// 每次 Create 都会读取最新的 AppSettings.ConfigDirectory，保证配置变化后路径立即生效。
/// </summary>
public class DatabaseProvider(AppSettings appSettings)
{
    private const string EfProductVersion = "10.0.10";
    private const string ProductionLogInitialMigration = "20260731070824_InitialSchema";
    private const string AlarmEventInitialMigration = "20260731070831_InitialSchema";
    private const string StatusTransitionInitialMigration = "20260731070839_InitialSchema";
    private const string WorkOrderInitialMigration = "20260731070847_InitialSchema";
    private const string DefectHistoryInitialMigration = "20260816190001_InitialSchema";
    private const string AuditInitialMigration = "20260816190000_InitialSchema";
    private const string DataSourceSnapshotLatestMigration = "20260818110000_AddValueIdentityAndTiming";

    private readonly AppSettings _appSettings = appSettings;
    /// <summary>全部历史/业务数据库文件名（配置目录下的 SQLite 文件，整目录快照与维护遍历共用）。</summary>
    public static IReadOnlyList<string> HistoryDatabaseFiles { get; } =
    [
        "production_logs.db",
        "alarm_events.db",
        "status_transitions.db",
        "work_orders.db",
        "defect_history.db",
        "audit_logs.db",
        "datasource_snapshots.db",
        "sn_events.db",
        "quality.db",
    ];

    public AppSettings AppSettings => _appSettings;

    public ProductionLogDbContext CreateProductionLogContext() => new(_appSettings);
    public AlarmEventDbContext CreateAlarmEventContext() => new(_appSettings);
    public StatusTransitionDbContext CreateStatusTransitionContext() => new(_appSettings);
    public WorkOrderDbContext CreateWorkOrderContext() => new(_appSettings);
    public DefectHistoryDbContext CreateDefectHistoryContext() => new(_appSettings);
    public AuditDbContext CreateAuditContext() => new(_appSettings);
    public DataSourceSnapshotDbContext CreateDataSourceSnapshotContext() => new(_appSettings);
    public SnEventDbContext CreateSnEventContext() => new(_appSettings);
    public QualityDbContext CreateQualityContext() => new(_appSettings);

    /// <summary>
    /// 启动期数据库 schema 初始化。
    /// 新数据库和已接入 EF 的数据库使用标准 Migrate；
    /// 旧版本通过 EnsureCreated 创建、但没有 EF 历史表的数据库先建立基线，避免重复建表。
    /// </summary>
    public void EnsureCreatedAll()
    {
        MigrateContext(
            CreateProductionLogContext(),
            "ProductionLogs",
            ProductionLogInitialMigration,
            ApplyProductionLogLegacyPatch);
        MigrateContext(
            CreateAlarmEventContext(),
            "AlarmEvents",
            AlarmEventInitialMigration,
            ApplyAlarmEventsLegacyPatch);
        MigrateContext(
            CreateStatusTransitionContext(),
            "StatusTransitions",
            StatusTransitionInitialMigration,
            ApplyStatusTransitionLegacyPatch);
        MigrateContext(
            CreateWorkOrderContext(),
            "WorkOrders",
            WorkOrderInitialMigration,
            ApplyWorkOrderLegacyPatch);
        // 缺陷历史/审计统一走 EF 迁移（收敛"EnsureCreated + 手写补丁"双轨制，修复 #15）：
        // MigrateContext 的 legacy patch 负责把旧 EnsureCreated 库平滑升级到 EF 迁移基线。
        MigrateContext(
            CreateDefectHistoryContext(),
            "DefectSnapshots",
            DefectHistoryInitialMigration,
            static (_, _) => { });
        MigrateContext(
            CreateAuditContext(),
            "AuditEntries",
            AuditInitialMigration,
            ApplyAuditLegacyPatch);
        MigrateContext(
            CreateDataSourceSnapshotContext(),
            "DataSourceSnapshots",
            DataSourceSnapshotLatestMigration,
            ApplyDataSourceSnapshotLegacyPatch);
        // 序列号事件库：全新数据库无历史版本，直接 EnsureCreated 建表
        // （sn_events.db 为本次新增，不存在"旧版表升级"路径；将来加列走 legacy patch 幂等补列）。
        using (var snContext = CreateSnEventContext())
            snContext.Database.EnsureCreated();
        // 质量体系库：全新数据库无历史版本，直接 EnsureCreated 建表（同 sn_events.db 模式）；
        // 已存在的旧库通过幂等补列升级（抽样方案字段）。
        using (var qualityContext = CreateQualityContext())
        {
            qualityContext.Database.EnsureCreated();
            ApplyQualityLegacyPatch(qualityContext);
        }
    }

    /// <summary>quality.db 旧库幂等补列（只有 EnsureCreated，无 EF 迁移历史）。</summary>
    private static void ApplyQualityLegacyPatch(QualityDbContext context)
    {
        var connection = (SqliteConnection)context.Database.GetDbConnection();
        var shouldClose = connection.State != System.Data.ConnectionState.Open;
        if (shouldClose)
            connection.Open();
        try
        {
            using var transaction = connection.BeginTransaction();
            EnsureColumn(connection, transaction, "Inspections", "LotSize", "INTEGER");
            EnsureColumn(connection, transaction, "Inspections", "Aql", "REAL");
            EnsureColumn(connection, transaction, "Inspections", "AcceptanceNumber", "INTEGER");
            EnsureColumn(connection, transaction, "Inspections", "RejectionNumber", "INTEGER");
            // 编号唯一约束：旧库索引为普通索引且可能存在历史重复号，先对重复项重新编号再建唯一索引。
            EnsureUniqueNumberIndex(
                connection, transaction, "Inspections", "InspectionNo", "IX_Inspections_InspectionNo", "QI-");
            EnsureUniqueNumberIndex(
                connection, transaction, "Nonconformances", "NcrNo", "IX_Nonconformances_NcrNo", "NCR-");
            transaction.Commit();
        }
        finally
        {
            if (shouldClose)
                connection.Close();
        }
    }

    private void MigrateContext<TContext>(
        TContext context,
        string userTableName,
        string initialMigrationId,
        Action<SqliteConnection, SqliteTransaction> applyLegacyPatch)
        where TContext : DbContext
    {
        using (context)
        {
            var databasePath = context.Database.GetDbConnection().DataSource;
            if (!File.Exists(databasePath))
            {
                context.Database.Migrate();
                return;
            }

            using var connection = new SqliteConnection($"Data Source={databasePath};Cache=Shared");
            connection.Open();
            var hasMigrationHistory = TableExists(connection, "__EFMigrationsHistory");
            if (!hasMigrationHistory)
            {
                if (TableExists(connection, userTableName))
                {
                    BackupDatabase(databasePath);
                    using var transaction = connection.BeginTransaction();
                    applyLegacyPatch(connection, transaction);
                    if (!IsSchemaCompatible(context, connection, transaction, userTableName))
                    {
                        throw new InvalidOperationException(
                            $"数据库 {databasePath} 的旧版表 {userTableName} 结构不完整，无法建立 EF Core 迁移基线。" +
                            "请先备份数据库并执行数据迁移或恢复兼容版本。");
                    }
                    CreateMigrationHistory(connection, transaction);
                    InsertMigrationBaseline(connection, transaction, initialMigrationId);
                    transaction.Commit();
                    Log.Information("旧版数据库 {Database} 已建立 EF Core 迁移基线 {MigrationId}", databasePath, initialMigrationId);
                    return;
                }
            }

            connection.Close();
            var hasPendingMigrations = context.Database.GetPendingMigrations().Any();
            if (hasPendingMigrations)
                BackupDatabase(databasePath);
            context.Database.Migrate();
            using (var verifyConnection = new SqliteConnection($"Data Source={databasePath};Cache=Shared"))
            {
                verifyConnection.Open();
                if (!TableExists(verifyConnection, userTableName))
                    throw new InvalidOperationException(ServerText.Format("Db_MigrationMissingTable", "数据库 {0} 迁移后缺少关键表 {1}，已停止启动以避免数据写入异常。", databasePath, userTableName));
            }

            // 迁移可能被“事后修改”（例如把新列手工补进 InitialSchema 迁移）：
            // 已将其记录为“已应用”的既有库不会因 Migrate() 重跑而拿到新列，
            // 从而读写报 “no such column”。这里在 Migrate 之后统一再补一遍，
            // EnsureColumn / EnsureUniqueIndex 均幂等，对全新库与无历史旧库都是空操作。
            using (var patchConn = new SqliteConnection($"Data Source={databasePath};Cache=Shared"))
            {
                patchConn.Open();
                // 修复 #13：无待执行迁移时 legacy patch 仍可能补列（手工改坏结构的既有库），
                // 此时补一次迁移前备份，保证"legacy patch 改库必有备份"。
                if (!hasPendingMigrations)
                    BackupDatabase(databasePath);
                using var patchTx = patchConn.BeginTransaction();
                applyLegacyPatch(patchConn, patchTx);
                patchTx.Commit();
            }
        }
    }

    /// <summary>
    /// 用 SQLite 在线备份 API 把一个数据库文件完整复制到目标路径（WAL 下也保持一致快照，
    /// 不会拷贝到半截页）。源文件不存在返回 false。供整目录快照服务复用。
    /// </summary>
    public static bool BackupDatabaseFile(string sourcePath, string destinationPath)
    {
        if (!File.Exists(sourcePath)) return false;
        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        using var source = new SqliteConnection($"Data Source={sourcePath};Mode=ReadOnly;Cache=Shared;Pooling=False");
        using var destination = new SqliteConnection($"Data Source={destinationPath};Pooling=False");
        source.Open();
        destination.Open();
        source.BackupDatabase(destination);
        return true;
    }

    private static void BackupDatabase(string databasePath)
    {
        var backupPath = $"{databasePath}.pre-migration-{DateTime.Now:yyyyMMddHHmmssfff}.bak";
        using var source = new SqliteConnection($"Data Source={databasePath};Mode=ReadOnly;Cache=Shared");
        using var destination = new SqliteConnection($"Data Source={backupPath}");
        source.Open();
        destination.Open();
        source.BackupDatabase(destination);
        Log.Information("数据库迁移前备份完成 {Database} -> {Backup}", databasePath, backupPath);
        PruneOldBackups(databasePath);
    }

    /// <summary>
    /// 仅保留每个数据库最近 N 个迁移前备份，删除更早的 <c>*.pre-migration-*.bak</c>。
    /// 防止启动期反复备份（如进程崩溃重启循环）导致磁盘被撑满。
    /// 备份文件名含可字典序排序的 UTC 时间戳，按文件名降序取最新 N 个。
    /// </summary>
    private static void PruneOldBackups(string databasePath, int keep = 3)
    {
        try
        {
            var directory = Path.GetDirectoryName(databasePath) ?? ".";
            var prefix = Path.GetFileName(databasePath) + ".pre-migration-";
            var staleBackups = Directory
                .EnumerateFiles(directory, prefix + "*.bak")
                .Select(p => Path.GetFileName(p)!)
                .OrderByDescending(name => name)
                .Skip(keep)
                .Select(name => Path.Combine(directory, name))
                .ToList();
            foreach (var stale in staleBackups)
            {
                File.Delete(stale);
                Log.Information("已清理过期迁移备份 {Backup}", stale);
            }
        }
        catch (Exception ex)
        {
            // 清理失败不应阻断启动；仅记录警告。
            Log.Warning(ex, "清理过期迁移备份失败（不影响启动）{Database}", databasePath);
        }
    }

    private static void ApplyProductionLogLegacyPatch(SqliteConnection connection, SqliteTransaction transaction)
    {
        EnsureColumn(connection, transaction, "ProductionLogs", "WorkOrderId", "INTEGER");
        EnsureIndex(connection, transaction, "IX_ProductionLogs_WorkOrderId", "ProductionLogs", "WorkOrderId");
        // EventId 幂等键（恢复文件回放去重）：旧库无此列时补列 + 唯一索引
        EnsureColumn(connection, transaction, "ProductionLogs", "EventId", "TEXT");
        EnsureUniqueIndex(connection, transaction, "IX_ProductionLogs_EventId", "ProductionLogs", "EventId");
    }

    private static void ApplyStatusTransitionLegacyPatch(SqliteConnection connection, SqliteTransaction transaction)
    {
        EnsureColumn(connection, transaction, "StatusTransitions", "OfflineCause", "INTEGER NOT NULL DEFAULT 0");
    }

    private static void ApplyWorkOrderLegacyPatch(SqliteConnection connection, SqliteTransaction transaction)
    {
        EnsureColumn(connection, transaction, "WorkOrders", "CompletedOkCount", "INTEGER");
        EnsureColumn(connection, transaction, "WorkOrders", "CompletedNgCount", "INTEGER");
        // 状态时间戳（工单详情时间线）。老库（EnsureCreated / 已记录迁移的库）由 Migrate 后
        // 的统一补丁路径幂等补齐（ApplyWorkOrderLegacyPatch 在 MigrateContext 中总会执行一次）。
        EnsureColumn(connection, transaction, "WorkOrders", "StartedAt", "TEXT");
        EnsureColumn(connection, transaction, "WorkOrders", "CompletedAt", "TEXT");
    }

    private static void ApplyAuditLegacyPatch(SqliteConnection connection, SqliteTransaction transaction)
    {
        // 旧 EnsureCreated 库缺 BeforeJson/AfterJson 列与索引（EnsureCreated 不会修改已存在的表），幂等补齐。
        // 索引也一并补齐，保证 MigrateContext 的 IsSchemaCompatible 对旧库能通过并建立迁移基线。
        EnsureColumn(connection, transaction, "AuditEntries", "BeforeJson", "TEXT");
        EnsureColumn(connection, transaction, "AuditEntries", "AfterJson", "TEXT");
        EnsureColumn(connection, transaction, "AuditEntries", "ChainHash", "TEXT");
        EnsureIndex(connection, transaction, "IX_AuditEntries_Timestamp", "AuditEntries", "Timestamp");
        EnsureIndex(connection, transaction, "IX_AuditEntries_Operator", "AuditEntries", "Operator");
        EnsureIndex(connection, transaction, "IX_AuditEntries_Action", "AuditEntries", "Action");
        EnsureCompositeIndex(connection, transaction, "IX_AuditEntries_TargetType_TargetId", "AuditEntries", "TargetType", "TargetId");
    }

    /// <summary>
    /// 报警库幂等补丁：确保 ActiveAlarmStates 快照表存在。
    /// 已迁移库由 EF 迁移 AddActiveAlarmStates 建表；此处兜底极旧/手工库（CREATE IF NOT EXISTS 幂等，空操作无害）。
    /// </summary>
    private static void ApplyAlarmEventsLegacyPatch(SqliteConnection connection, SqliteTransaction transaction)
    {
        using (var create = connection.CreateCommand())
        {
            create.Transaction = transaction;
            create.CommandText =
                "CREATE TABLE IF NOT EXISTS \"ActiveAlarmStates\"" +
                " (\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_ActiveAlarmStates\" PRIMARY KEY AUTOINCREMENT," +
                " \"DeviceId\" TEXT NOT NULL, \"DeviceName\" TEXT NOT NULL, \"AlarmId\" TEXT NOT NULL," +
                " \"AlarmName\" TEXT NOT NULL, \"PlcAddress\" TEXT NOT NULL, \"IsActive\" INTEGER NOT NULL," +
                " \"TriggeredAt\" TEXT NOT NULL, \"ShiftName\" TEXT NOT NULL, \"UpdatedAt\" TEXT NOT NULL)";
            create.ExecuteNonQuery();
        }
        using (var index = connection.CreateCommand())
        {
            index.Transaction = transaction;
            index.CommandText = "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_ActiveAlarmStates_DeviceId_AlarmId\" ON \"ActiveAlarmStates\" (\"DeviceId\", \"AlarmId\")";
            index.ExecuteNonQuery();
        }
        EnsureIndex(connection, transaction, "IX_ActiveAlarmStates_IsActive", "ActiveAlarmStates", "IsActive");
    }

    private static void ApplyDataSourceSnapshotLegacyPatch(SqliteConnection connection, SqliteTransaction transaction)
    {
        EnsureColumn(connection, transaction, "DataSourceSnapshots", "DataType", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(connection, transaction, "DataSourceSnapshots", "FloatValue", "REAL");
        EnsureColumn(connection, transaction, "DataSourceSnapshots", "BoolValue", "INTEGER");
        EnsureColumn(connection, transaction, "DataSourceSnapshots", "StringValue", "TEXT");
        EnsureColumn(connection, transaction, "DataSourceSnapshots", "ValueId", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, transaction, "DataSourceSnapshots", "PersistedAt", "TEXT NOT NULL DEFAULT '0001-01-01 00:00:00'");

        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE \"DataSourceSnapshots\" SET \"PersistedAt\" = \"Timestamp\" WHERE \"PersistedAt\" = '0001-01-01 00:00:00'";
            update.ExecuteNonQuery();
        }

        EnsureCompositeIndex(
            connection,
            transaction,
            "IX_DataSourceSnapshots_DeviceId_SourceId_ValueId_Timestamp",
            "DataSourceSnapshots",
            "DeviceId",
            "SourceId",
            "ValueId",
            "Timestamp");
    }

    private static bool TableExists(SqliteConnection connection, string tableName)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name LIMIT 1";
        command.Parameters.AddWithValue("$name", tableName);
        return command.ExecuteScalar() != null;
    }

    private static void CreateMigrationHistory(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "CREATE TABLE IF NOT EXISTS \"__EFMigrationsHistory\" (\"MigrationId\" TEXT NOT NULL CONSTRAINT \"PK___EFMigrationsHistory\" PRIMARY KEY, \"ProductVersion\" TEXT NOT NULL)";
        command.ExecuteNonQuery();
    }

    private static void InsertMigrationBaseline(SqliteConnection connection, SqliteTransaction transaction, string migrationId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT OR IGNORE INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ($id, $version)";
        command.Parameters.AddWithValue("$id", migrationId);
        command.Parameters.AddWithValue("$version", EfProductVersion);
        command.ExecuteNonQuery();
    }

    private static bool IsSchemaCompatible(
        DbContext context,
        SqliteConnection connection,
        SqliteTransaction transaction,
        string tableName)
    {
        var entityType = context.Model.GetEntityTypes().Single(e => e.GetTableName() == tableName);
        var storeObject = StoreObjectIdentifier.Table(tableName, schema: null);
        var expectedColumns = entityType.GetProperties()
            .Select(property => property.GetColumnName(storeObject))
            .Where(column => !string.IsNullOrWhiteSpace(column))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var actualColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA table_info(\"{tableName}\")";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            actualColumns.Add(reader.GetString(1));

        if (!expectedColumns.IsSubsetOf(actualColumns))
            return false;

        var actualIndexes = new List<string[]>();
        using (var indexList = connection.CreateCommand())
        {
            indexList.Transaction = transaction;
            indexList.CommandText = $"PRAGMA index_list(\"{tableName}\")";
            using var indexReader = indexList.ExecuteReader();
            while (indexReader.Read())
            {
                var indexName = indexReader.GetString(1);
                using var indexInfo = connection.CreateCommand();
                indexInfo.Transaction = transaction;
                indexInfo.CommandText = $"PRAGMA index_info(\"{indexName.Replace("\"", "\"\"")}\")";
                using var infoReader = indexInfo.ExecuteReader();
                var columns = new List<(int Order, string Name)>();
                while (infoReader.Read())
                    columns.Add((infoReader.GetInt32(0), infoReader.GetString(2)));
                actualIndexes.Add(columns.OrderBy(column => column.Order).Select(column => column.Name).ToArray());
            }
        }

        var expectedIndexes = entityType.GetIndexes()
            .Select(index => index.Properties
                .Select(property => property.GetColumnName(storeObject))
                .Where(column => !string.IsNullOrWhiteSpace(column))
                .ToArray())
            .ToList();

        return expectedIndexes.All(expected => actualIndexes.Any(actual => actual.SequenceEqual(expected, StringComparer.OrdinalIgnoreCase)));
    }

    private static void EnsureColumn(SqliteConnection connection, SqliteTransaction transaction, string tableName, string columnName, string columnType)
    {
        using var check = connection.CreateCommand();
        check.Transaction = transaction;
        check.CommandText = $"PRAGMA table_info(\"{tableName}\")";
        using var reader = check.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.Ordinal))
                return;
        }

        using var add = connection.CreateCommand();
        add.Transaction = transaction;
        add.CommandText = $"ALTER TABLE \"{tableName}\" ADD COLUMN \"{columnName}\" {columnType}";
        add.ExecuteNonQuery();
    }

    private static void EnsureIndex(SqliteConnection connection, SqliteTransaction transaction, string indexName, string tableName, string columnName)
    {
        using var index = connection.CreateCommand();
        index.Transaction = transaction;
        index.CommandText = $"CREATE INDEX IF NOT EXISTS \"{indexName}\" ON \"{tableName}\" (\"{columnName}\")";
        index.ExecuteNonQuery();
    }

    private static void EnsureUniqueIndex(SqliteConnection connection, SqliteTransaction transaction, string indexName, string tableName, string columnName)
    {
        using var index = connection.CreateCommand();
        index.Transaction = transaction;
        index.CommandText = $"CREATE UNIQUE INDEX IF NOT EXISTS \"{indexName}\" ON \"{tableName}\" (\"{columnName}\")";
        index.ExecuteNonQuery();
    }

    /// <summary>确保指定编号列存在唯一索引：若已有唯一索引则跳过；否则先修复历史重复号再重建唯一索引。</summary>
    private static void EnsureUniqueNumberIndex(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string tableName,
        string columnName,
        string indexName,
        string numberPrefix)
    {
        if (IsUniqueIndex(connection, transaction, indexName))
            return;

        var repaired = DedupeNumberColumn(connection, transaction, tableName, columnName, numberPrefix);
        if (repaired > 0)
        {
            Log.Warning(
                "quality.db 表 {Table} 的 {Column} 存在重复编号，已为 {Count} 条记录重新编号以建立唯一约束",
                tableName, columnName, repaired);
        }

        using (var drop = connection.CreateCommand())
        {
            drop.Transaction = transaction;
            drop.CommandText = $"DROP INDEX IF EXISTS \"{indexName}\"";
            drop.ExecuteNonQuery();
        }
        EnsureUniqueIndex(connection, transaction, indexName, tableName, columnName);
    }

    private static bool IsUniqueIndex(SqliteConnection connection, SqliteTransaction transaction, string indexName)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = $name LIMIT 1";
        command.Parameters.AddWithValue("$name", indexName);
        return command.ExecuteScalar() is string sql
               && sql.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>对重复编号仅保留 Id 最小的一条，其余改为 "{原编号}-{Id}"（必要时追加序号避开已有编号）。</summary>
    private static int DedupeNumberColumn(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string tableName,
        string columnName,
        string numberPrefix)
    {
        var rows = new List<(long Id, string Number)>();
        using (var duplicates = connection.CreateCommand())
        {
            duplicates.Transaction = transaction;
            duplicates.CommandText =
                $"SELECT \"Id\", \"{columnName}\" FROM \"{tableName}\" " +
                $"WHERE \"{columnName}\" IN (SELECT \"{columnName}\" FROM \"{tableName}\" " +
                $"GROUP BY \"{columnName}\" HAVING COUNT(*) > 1) ORDER BY \"Id\"";
            using var reader = duplicates.ExecuteReader();
            while (reader.Read())
                rows.Add((reader.GetInt64(0), reader.IsDBNull(1) ? string.Empty : reader.GetString(1)));
        }
        if (rows.Count == 0)
            return 0;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var repaired = 0;
        foreach (var (id, number) in rows)
        {
            if (seen.Add(number))
                continue; // 重复组内保留首条（Id 最小）

            var replacement = MakeUniqueNumber(
                connection, transaction, tableName, columnName, number, numberPrefix, id);
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = $"UPDATE \"{tableName}\" SET \"{columnName}\" = $value WHERE \"Id\" = $id";
            update.Parameters.AddWithValue("$value", replacement);
            update.Parameters.AddWithValue("$id", id);
            update.ExecuteNonQuery();
            seen.Add(replacement);
            repaired++;
        }
        return repaired;
    }

    private static string MakeUniqueNumber(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string tableName,
        string columnName,
        string number,
        string numberPrefix,
        long id)
    {
        var baseNumber = string.IsNullOrWhiteSpace(number) ? numberPrefix : number.Trim();
        for (var attempt = 0; ; attempt++)
        {
            var suffix = attempt == 0 ? $"-{id}" : $"-{id}-{attempt}";
            var maxBaseLength = Math.Max(1, 64 - suffix.Length);
            var candidate = (baseNumber.Length > maxBaseLength ? baseNumber[..maxBaseLength] : baseNumber) + suffix;
            using var check = connection.CreateCommand();
            check.Transaction = transaction;
            check.CommandText = $"SELECT 1 FROM \"{tableName}\" WHERE \"{columnName}\" = $value LIMIT 1";
            check.Parameters.AddWithValue("$value", candidate);
            if (check.ExecuteScalar() is null)
                return candidate;
        }
    }

    private static void EnsureCompositeIndex(SqliteConnection connection, SqliteTransaction transaction, string indexName, string tableName, string column1, string column2)
    {
        using var index = connection.CreateCommand();
        index.Transaction = transaction;
        index.CommandText = $"CREATE INDEX IF NOT EXISTS \"{indexName}\" ON \"{tableName}\" (\"{column1}\", \"{column2}\")";
        index.ExecuteNonQuery();
    }

    private static void EnsureCompositeIndex(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string indexName,
        string tableName,
        string column1,
        string column2,
        string column3,
        string column4)
    {
        using var index = connection.CreateCommand();
        index.Transaction = transaction;
        index.CommandText = $"CREATE INDEX IF NOT EXISTS \"{indexName}\" ON \"{tableName}\" (\"{column1}\", \"{column2}\", \"{column3}\", \"{column4}\")";
        index.ExecuteNonQuery();
    }

    /// <summary>
    /// 对所有 SQLite 数据库文件执行启动期初始化：
    /// - journal_mode=WAL：数据库级别的持久化设置（写入 db 头部），只需执行一次。
    ///   PLC 轮询线程写入 + UI 线程查询并发时，WAL 允许读不阻塞写、写不阻塞读，
    ///   默认 journal_mode=delete 下写事务会独占数据库，并发读会抛 SQLITE_BUSY。
    /// - temp_store=MEMORY：将临时表和索引存于内存而非磁盘，避免高频 IO。
    ///   虽然 SqlitePragmaInterceptor 每次连接也会设置，但启动期设置一次可让数据库文件头部
    ///   记录此偏好（部分 SQLite 构建会持久化此设置）。
    /// - busy_timeout=5000：等待锁最多 5 秒，避免 checkpoint 时因残留连接立即失败。
    /// - wal_checkpoint(TRUNCATE)：强制将 WAL 帧写回主库并截断 WAL 文件。
    ///   上次进程若被强制终止（如 Task Manager / 崩溃），WAL 可能停留在最大尺寸（~4MB），
    ///   新进程启动后无法写入（WAL 已满且 checkpoint 无法推进），导致所有数据库写入静默失败。
    ///   启动期强制 checkpoint+TRUNCATE 可从此状态恢复。
    /// 应在 EnsureCreated 之后调用。
    /// </summary>
    public void EnsureWalModeEnabled()
    {
        _appSettings.EnsureDirectory();
        foreach (var dbFile in HistoryDatabaseFiles)
        {
            var path = _appSettings.GetFilePath(dbFile);
            // Cache=Shared 与 DbContext OnConfiguring 保持一致，确保启动期初始化连接
            // 与运行时连接共享相同的缓存策略，避免重复加载页
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Cache=Shared");
            conn.Open();
            using var cmd = conn.CreateCommand();
            // 多条 PRAGMA 用分号分隔，一次执行减少 IO 往返
            cmd.CommandText =
                "PRAGMA journal_mode=WAL;" +
                "PRAGMA temp_store=MEMORY;" +
                "PRAGMA busy_timeout=5000;" +
                "PRAGMA wal_checkpoint(TRUNCATE);";
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// 运行期定期 WAL checkpoint：将四个数据库的 WAL 数据合并回主 .db 文件并截断 WAL。
    /// SQLite 默认 auto-checkpoint 在 1000 页（约 4MB）时触发 PASSIVE checkpoint，
    /// 但 Cache=Shared + 连接池模式下可能无法正常完成，导致 WAL 满后写入静默停止。
    /// HistoryService 每 5 分钟调用此方法，防止长时间运行后数据丢失。
    /// 使用 PASSIVE 模式：不阻塞读写操作，只合并已完成的 WAL 帧。
    /// </summary>
    public void CheckpointAll()
    {
        _appSettings.EnsureDirectory();
        foreach (var dbFile in HistoryDatabaseFiles)
        {
            var path = _appSettings.GetFilePath(dbFile);
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Cache=Shared");
            conn.Open();
            using var cmd = conn.CreateCommand();
            // PASSIVE：不阻塞并发读写，只合并已完成的 WAL 帧；TRUNCATE 在 PASSIVE 后截断 WAL 文件
            cmd.CommandText = "PRAGMA wal_checkpoint(PASSIVE);";
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// 生产历史库可写性探测（readiness 探针用）：PRAGMA quick_check 校验库完整性 +
    /// BEGIN IMMEDIATE 事务获取写锁并回滚（不产生任何数据变更），
    /// 可同时发现库损坏、磁盘只读/满、WAL 写锁无法获取等问题。
    /// 返回 null 表示可写；否则返回错误描述。
    /// </summary>
    public string? ProbeWriteAccess()
    {
        try
        {
            _appSettings.EnsureDirectory();
            var path = _appSettings.GetFilePath("production_logs.db");
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Cache=Shared");
            conn.Open();
            using (var check = conn.CreateCommand())
            {
                check.CommandText = "PRAGMA quick_check;";
                var result = (string?)check.ExecuteScalar();
                if (!string.IsNullOrEmpty(result) && !string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                    return $"production_logs.db 完整性检查失败：{result}";
            }
            using (var writeLock = conn.CreateCommand())
            {
                writeLock.CommandText = "BEGIN IMMEDIATE;";
                writeLock.ExecuteNonQuery();
                using (var rollback = conn.CreateCommand())
                {
                    rollback.CommandText = "ROLLBACK;";
                    rollback.ExecuteNonQuery();
                }
            }
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}

/// <summary>
/// SQLite PRAGMA 拦截器：每次连接打开时设置以下 PRAGMA：
/// - synchronous=NORMAL：WAL 模式下足够安全且性能更好（默认 FULL 每次提交都 fsync）
/// - busy_timeout=5000：防止并发写时立即抛 SQLITE_BUSY，改为等待最多 5 秒
/// - temp_store=MEMORY：临时表和索引存于内存，避免磁盘 IO（默认 FILE）
/// - mmap_size=268435456：启用 256MB 内存映射 IO，提升读取性能
/// 这些 PRAGMA 是连接级别（非持久化），每次新连接都需要设置，故用拦截器自动处理。
/// </summary>
internal sealed class SqlitePragmaInterceptor : DbConnectionInterceptor
{
    public static readonly SqlitePragmaInterceptor Instance = new();

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText =
            "PRAGMA synchronous=NORMAL;" +
            "PRAGMA busy_timeout=5000;" +
            "PRAGMA temp_store=MEMORY;" +
            "PRAGMA mmap_size=268435456;";
        cmd.ExecuteNonQuery();
    }

    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ConnectionOpened(connection, eventData);
        return Task.CompletedTask;
    }
}

/// <summary>
/// 各 DbContext 的公共基类：统一处理 OnConfiguring（EnsureDirectory + SQLite + PRAGMA 拦截器）。
/// 子类只需声明对应的数据库文件名和 DbSet，消除 OnConfiguring 重复代码。
/// 各 DbContext 保持独立（各自对应不同的 .db 文件），仅共享配置逻辑。
/// </summary>
public abstract class KanbanDbContextBase : DbContext
{
    private readonly AppSettings _appSettings;
    private readonly string _dbFileName;

    /// <param name="appSettings">应用配置，提供配置目录</param>
    /// <param name="dbFileName">数据库文件名（如 "production_logs.db"）</param>
    protected KanbanDbContextBase(AppSettings appSettings, string dbFileName)
    {
        _appSettings = appSettings;
        _dbFileName = dbFileName;
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        _appSettings.EnsureDirectory();
        var dbPath = _appSettings.GetFilePath(_dbFileName);
        // Cache=Shared 启用共享缓存模式：同一进程内多个连接共享页缓存，
        // 减少重复 IO 读取，并允许 WAL 模式下读连接复用缓存页。
        optionsBuilder.UseSqlite($"Data Source={dbPath};Cache=Shared")
            .AddInterceptors(SqlitePragmaInterceptor.Instance);
    }
}
