using System.Globalization;
using System.IO;
using System.Text;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace MainAPP.Services;

public interface IAssistantSqlExecutor
{
    string Execute(string tool, string database, string sql, CancellationToken cancellationToken);
}

/// <summary>
/// AI 问答的直连 SQL 工具。只接受白名单数据库和单条语句：
/// 查询走只读连接；写入默认禁止（AI 默认只读），仅当策略显式放行且经人工审批时才执行，
/// 且保留影响行数上限、超限回滚、WHERE 要求与审计记录。
/// </summary>
public sealed class AssistantSqlExecutor : IAssistantSqlExecutor
{
    public const int MaxReadRows = 200;
    public const int MaxWriteRows = 500;
    private const int CommandTimeoutSeconds = 5;

    /// <summary>只读白名单：逻辑库名 → Config 目录下的 SQLite 文件名。</summary>
    public static readonly IReadOnlyDictionary<string, string> ReadDatabases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["production_logs"] = "production_logs.db",
        ["alarm_events"] = "alarm_events.db",
        ["status_transitions"] = "status_transitions.db",
        ["work_orders"] = "work_orders.db",
        ["defect_history"] = "defect_history.db",
        ["audit_logs"] = "audit_logs.db",
        ["datasource_snapshots"] = "datasource_snapshots.db",
        ["sn_events"] = "sn_events.db",
        ["quality"] = "quality.db",
    };

    /// <summary>旧名称兼容别名：仅代表可读数据库，不代表允许写入。</summary>
    public static IReadOnlyDictionary<string, string> Databases => ReadDatabases;

    /// <summary>
    /// 可写候选名单：与读白名单分离。只有同时在此名单且策略等级不是 L3 的库，
    /// 经显式白名单放行与人工审批后才允许写入；新增只读库不会顺带获得写权限。
    /// </summary>
    public static readonly IReadOnlySet<string> WritableDatabases =
        AssistantActionPolicy.DatabasePolicies
            .Where(pair => pair.Value.Level != AssistantActionLevel.L3)
            .Select(pair => pair.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> QueryFirstKeywords = new(StringComparer.OrdinalIgnoreCase) { "SELECT", "WITH" };
    private static readonly HashSet<string> WriteFirstKeywords = new(StringComparer.OrdinalIgnoreCase) { "INSERT", "UPDATE", "DELETE", "REPLACE" };

    private static readonly HashSet<string> QueryForbidden = new(StringComparer.OrdinalIgnoreCase)
    {
        "INSERT", "UPDATE", "DELETE", "REPLACE", "DROP", "ALTER", "CREATE", "ATTACH", "DETACH",
        "PRAGMA", "VACUUM", "REINDEX", "ANALYZE", "TRIGGER", "BEGIN", "COMMIT", "ROLLBACK",
        "SAVEPOINT", "RELEASE", "LOAD_EXTENSION", "READFILE", "WRITEFILE",
    };

    private static readonly HashSet<string> WriteForbidden = new(StringComparer.OrdinalIgnoreCase)
    {
        "DROP", "ALTER", "CREATE", "ATTACH", "DETACH", "PRAGMA", "VACUUM", "REINDEX", "ANALYZE",
        "TRIGGER", "BEGIN", "COMMIT", "ROLLBACK", "SAVEPOINT", "RELEASE", "LOAD_EXTENSION", "READFILE", "WRITEFILE",
    };

    private readonly AppSettings _settings;
    private readonly ILogger<AssistantSqlExecutor> _logger;
    private readonly AssistantActionPolicy _policy;
    private readonly IAssistantActionApprovalService? _approvals;
    private readonly AssistantActionAuditService? _audit;

    public AssistantSqlExecutor(AppSettings settings, ILogger<AssistantSqlExecutor> logger)
        : this(settings, logger, AssistantActionPolicy.Default, null, null)
    {
    }

    public AssistantSqlExecutor(
        AppSettings settings,
        ILogger<AssistantSqlExecutor> logger,
        AssistantActionPolicy? policy,
        IAssistantActionApprovalService? approvals = null,
        AssistantActionAuditService? audit = null)
    {
        _settings = settings;
        _logger = logger;
        _policy = policy ?? AssistantActionPolicy.Default;
        _approvals = approvals;
        _audit = audit;
    }

    public string Execute(string tool, string database, string sql, CancellationToken cancellationToken)
    {
        var write = string.Equals(tool, "execute_sql", StringComparison.Ordinal);
        var name = (database ?? "").Trim();
        if (!ReadDatabases.TryGetValue(name, out var fileName))
            return "没有这个数据库。可选：" + string.Join("、", ReadDatabases.Keys) + "。";
        if (write && !WritableDatabases.Contains(name))
        {
            var denied = _policy.DecideSqlWrite(name);
            _audit?.RecordSqlDenied(name, sql ?? "", denied.Reason);
            return string.Format(AssistantActionVocabulary.SqlWriteForbidden, name, denied.Reason);
        }

        var path = _settings.GetFilePath(fileName);
        if (!File.Exists(path))
            return $"数据库文件不存在：{fileName}";

        if (!TryPrepare(sql, write, out var prepared, out var problem))
            return problem;

        try
        {
            return write
                ? ExecuteWrite(name, path, prepared, cancellationToken)
                : RunRead(path, prepared, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqliteException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (SqliteException ex)
        {
            _logger.LogWarning(ex, "AI 执行 SQL 失败 {Database}", name);
            if (write)
                AuditLog.Record("Assistant.SqlWrite", "Database", name, succeeded: false, detail: prepared);
            return "SQL 执行失败：" + ex.Message;
        }
    }

    /// <summary>
    /// 写入闸门：默认只读直接拒绝；白名单内且等级为 L2 的数据库必须经人工审批；
    /// L3 数据库（生产历史、质量记录、审计记录等）任何角色都不可写入。
    /// </summary>
    private string ExecuteWrite(string database, string path, string sql, CancellationToken cancellationToken)
    {
        var decision = _policy.DecideSqlWrite(database);
        if (!decision.Allowed)
        {
            _audit?.RecordSqlDenied(database, sql, decision.Reason);
            return string.Format(AssistantActionVocabulary.SqlWriteForbidden, database, decision.Reason);
        }

        if (decision.RequiresApproval)
        {
            if (_approvals == null)
            {
                _audit?.RecordSqlDenied(database, sql, AssistantActionVocabulary.ApprovalUnavailable);
                return string.Format(AssistantActionVocabulary.SqlWriteForbidden, database, AssistantActionVocabulary.ApprovalUnavailable);
            }

            var preview = AssistantActionPreview.SqlWrite(database, sql, decision.Level);
            return _approvals.Execute(preview, () => RunWrite(database, path, sql, cancellationToken), DateTime.Now).Message;
        }

        return RunWrite(database, path, sql, cancellationToken).Message;
    }

    private static string RunRead(string path, string sql, CancellationToken cancellationToken)
    {
        using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Cache=Shared");
        connection.Open();
        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA query_only=ON; PRAGMA busy_timeout=5000;";
            pragma.ExecuteNonQuery();
        }

        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = CommandTimeoutSeconds;
        using var registration = cancellationToken.Register(() => TryCancel(command));
        using var reader = command.ExecuteReader();

        var columns = reader.FieldCount;
        if (columns == 0)
            return "查询完成，没有可显示的列。";

        var headers = new string[columns];
        for (var i = 0; i < columns; i++)
            headers[i] = reader.GetName(i);

        var lines = new List<string> { string.Join(" | ", headers) };
        var rows = 0;
        var truncated = false;
        while (reader.Read())
        {
            if (rows >= MaxReadRows)
            {
                truncated = true;
                break;
            }

            var values = new string[columns];
            for (var i = 0; i < columns; i++)
                values[i] = FormatValue(reader, i);
            lines.Add(string.Join(" | ", values));
            rows++;
        }

        if (rows == 0)
            return "查询完成，没有返回数据行（列：" + string.Join("、", headers) + "）。";
        lines.Add(truncated ? $"（只列前 {MaxReadRows} 行，结果还没跑完）" : $"（共 {rows} 行）");
        return string.Join("\n", lines);
    }

    private static AssistantActionResult RunWrite(string database, string path, string sql, CancellationToken cancellationToken)
    {
        using var connection = new SqliteConnection($"Data Source={path};Mode=ReadWrite;Cache=Shared");
        connection.Open();
        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA busy_timeout=5000;";
            pragma.ExecuteNonQuery();
        }

        using var transaction = connection.BeginTransaction();
        try
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            command.CommandTimeout = CommandTimeoutSeconds;
            using var registration = cancellationToken.Register(() => TryCancel(command));
            command.ExecuteNonQuery();

            using var changes = connection.CreateCommand();
            changes.Transaction = transaction;
            changes.CommandText = "SELECT changes();";
            var affected = Convert.ToInt64(changes.ExecuteScalar() ?? 0L, CultureInfo.InvariantCulture);
            if (affected > MaxWriteRows)
            {
                transaction.Rollback();
                AuditLog.Record("Assistant.SqlWrite", "Database", database, succeeded: false, detail: sql);
                return new AssistantActionResult(
                    AssistantActionOutcome.Failed,
                    $"单次写入最多 {MaxWriteRows} 行，本次影响 {affected} 行，已回滚。",
                    database,
                    false);
            }

            transaction.Commit();
            AuditLog.Record("Assistant.SqlWrite", "Database", database, succeeded: true, detail: sql);
            return new AssistantActionResult(
                AssistantActionOutcome.Executed,
                $"写入完成，影响 {affected} 行。",
                database,
                true);
        }
        catch
        {
            try
            {
                transaction.Rollback();
            }
            catch
            {
                // 事务可能已因错误回滚，忽略二次回滚失败。
            }

            throw;
        }
    }

    private static string FormatValue(SqliteDataReader reader, int index)
    {
        if (reader.IsDBNull(index))
            return "NULL";
        var value = reader.GetValue(index);
        return value switch
        {
            byte[] bytes => $"<blob {bytes.Length} 字节>",
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
        };
    }

    private static void TryCancel(SqliteCommand command)
    {
        try
        {
            command.Cancel();
        }
        catch
        {
            // 连接已释放时忽略取消失败。
        }
    }

    /// <summary>
    /// 校验并整理 SQL：只保留一条语句（丢弃末尾分号及之后的空白/注释），
    /// 按词法分析首关键字和禁用词，引号/注释里的内容不计入关键字。
    /// </summary>
    internal static bool TryPrepare(string? rawSql, bool write, out string prepared, out string problem)
    {
        prepared = "";
        problem = "";
        if (string.IsNullOrWhiteSpace(rawSql))
        {
            problem = "SQL 不能为空。";
            return false;
        }

        var sql = rawSql.Trim();
        var cleaned = new StringBuilder();
        var tokens = new List<string>();
        var word = new StringBuilder();

        void FlushWord()
        {
            if (word.Length == 0)
                return;
            tokens.Add(word.ToString());
            word.Clear();
        }

        var i = 0;
        while (i < sql.Length)
        {
            var c = sql[i];
            if (c is '\'' or '"' or '`')
            {
                FlushWord();
                var quote = c;
                cleaned.Append(c);
                i++;
                var closed = false;
                while (i < sql.Length)
                {
                    cleaned.Append(sql[i]);
                    if (sql[i] == quote)
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == quote)
                        {
                            cleaned.Append(sql[i + 1]);
                            i += 2;
                            continue;
                        }

                        i++;
                        closed = true;
                        break;
                    }

                    i++;
                }

                if (!closed)
                {
                    problem = "SQL 里有未闭合的引号。";
                    return false;
                }

                continue;
            }

            if (c == '[')
            {
                FlushWord();
                var close = sql.IndexOf(']', i + 1);
                if (close < 0)
                {
                    problem = "SQL 里有未闭合的方括号。";
                    return false;
                }

                cleaned.Append(sql, i, close - i + 1);
                i = close + 1;
                continue;
            }

            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                FlushWord();
                i += 2;
                while (i < sql.Length && sql[i] != '\n')
                    i++;
                cleaned.Append(' ');
                continue;
            }

            if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                FlushWord();
                var close = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    problem = "SQL 里有未闭合的注释。";
                    return false;
                }

                i = close + 2;
                cleaned.Append(' ');
                continue;
            }

            if (c == ';')
            {
                FlushWord();
                if (!IsOnlyTrivia(sql[(i + 1)..]))
                {
                    problem = "一次只能执行一条 SQL 语句。";
                    return false;
                }

                break;
            }

            if (char.IsLetter(c) || c == '_')
            {
                word.Append(c);
                cleaned.Append(c);
                i++;
                continue;
            }

            if (word.Length > 0 && (char.IsDigit(c) || c == '$'))
            {
                word.Append(c);
                cleaned.Append(c);
                i++;
                continue;
            }

            FlushWord();
            cleaned.Append(c);
            i++;
        }

        FlushWord();
        if (tokens.Count == 0)
        {
            problem = "SQL 不能为空。";
            return false;
        }

        var first = tokens[0];
        if (write)
        {
            if (!WriteFirstKeywords.Contains(first))
            {
                problem = "写入只支持 INSERT / UPDATE / DELETE / REPLACE 单条语句。";
                return false;
            }

            foreach (var token in tokens)
            {
                if (WriteForbidden.Contains(token))
                {
                    problem = $"写入语句不允许包含 {token.ToUpperInvariant()}。";
                    return false;
                }
            }

            if ((first.Equals("UPDATE", StringComparison.OrdinalIgnoreCase) || first.Equals("DELETE", StringComparison.OrdinalIgnoreCase))
                && !tokens.Any(token => token.Equals("WHERE", StringComparison.OrdinalIgnoreCase)))
            {
                problem = "UPDATE / DELETE 必须带 WHERE 条件。";
                return false;
            }
        }
        else
        {
            if (!QueryFirstKeywords.Contains(first))
            {
                problem = "查询只支持 SELECT / WITH 只读语句。";
                return false;
            }

            foreach (var token in tokens)
            {
                if (QueryForbidden.Contains(token))
                {
                    problem = $"查询语句不允许包含 {token.ToUpperInvariant()}。";
                    return false;
                }
            }
        }

        prepared = cleaned.ToString().Trim();
        if (prepared.Length == 0)
        {
            problem = "SQL 不能为空。";
            return false;
        }

        return true;
    }

    private static bool IsOnlyTrivia(string text)
    {
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            if (c == '-' && i + 1 < text.Length && text[i + 1] == '-')
            {
                i += 2;
                while (i < text.Length && text[i] != '\n')
                    i++;
                continue;
            }

            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0)
                    return false;
                i = close + 2;
                continue;
            }

            return false;
        }

        return true;
    }
}
