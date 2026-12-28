using System.IO;
using System.Text.Json;
using Kanban.Collector.Core.Services;
using Microsoft.Data.Sqlite;

namespace MainAPP.Services;

public sealed record AssistantSessionSummary(
    string Id,
    string Title,
    string DeviceName,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int TurnCount);

public sealed record AssistantPersistedTurn(
    bool IsUser,
    string Text,
    string TimeLabel,
    string Question,
    string Notice,
    string QueryTrace,
    DateTime QueriedAt);

public sealed record AssistantSessionData(
    AssistantSessionSummary Summary,
    IReadOnlyList<AssistantPersistedTurn> Turns,
    IReadOnlyList<AssistantChatMessage> Transcript);

/// <summary>
/// AI 助手多会话历史持久化存储（SQLite）：保存会话列表、UI 展示气泡以及模型多轮上下文，
/// 支持新建、切换、重命名、删除与重启后恢复最近会话。
/// </summary>
public sealed class AssistantSessionStore
{
    public const string DefaultFileName = "assistant_sessions.db";
    public const int MaxTitleLength = 40;

    private const string SchemaSql = """
        PRAGMA journal_mode = DELETE;
        CREATE TABLE IF NOT EXISTS sessions (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            device_name TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_sessions_updated ON sessions(updated_at DESC);
        CREATE TABLE IF NOT EXISTS turns (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            session_id TEXT NOT NULL,
            is_user INTEGER NOT NULL,
            text TEXT NOT NULL,
            time_label TEXT NOT NULL,
            question TEXT NOT NULL DEFAULT '',
            notice TEXT NOT NULL DEFAULT '',
            query_trace TEXT NOT NULL DEFAULT '',
            queried_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_turns_session ON turns(session_id, id);
        CREATE TABLE IF NOT EXISTS transcript_messages (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            session_id TEXT NOT NULL,
            role TEXT NOT NULL,
            content TEXT NULL,
            tool_calls_json TEXT NULL,
            tool_call_id TEXT NULL,
            name TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_transcript_session ON transcript_messages(session_id, id);
        """;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly string _connectionString;
    private readonly object _gate = new();
    private bool _initialized;

    public AssistantSessionStore(AppSettings settings)
        : this(settings.GetFilePath(DefaultFileName))
    {
    }

    public AssistantSessionStore(string dbPath)
    {
        var fullPath = Path.GetFullPath(dbPath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
    }

    public IReadOnlyList<AssistantSessionSummary> ListSessions(int limit = 30)
    {
        lock (_gate)
        {
            EnsureSchema();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT s.id, s.title, s.device_name, s.created_at, s.updated_at,
                       (SELECT COUNT(*) FROM turns t WHERE t.session_id = s.id) AS turn_count
                FROM sessions s
                ORDER BY s.updated_at DESC, s.rowid DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", Math.Max(1, limit));

            var list = new List<AssistantSessionSummary>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new AssistantSessionSummary(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    ParseTime(reader.GetString(3)),
                    ParseTime(reader.GetString(4)),
                    reader.GetInt32(5)));
            }
            return list;
        }
    }

    public AssistantSessionSummary CreateSession(string? title, string? deviceName, DateTime now)
    {
        var id = "SES-" + Guid.NewGuid().ToString("N")[..12];
        var cleanTitle = NormalizeTitle(title);
        var cleanDevice = (deviceName ?? "").Trim();
        var stamp = now.ToString("O");

        lock (_gate)
        {
            EnsureSchema();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO sessions (id, title, device_name, created_at, updated_at)
                VALUES ($id, $title, $device, $created, $updated);
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$title", cleanTitle);
            cmd.Parameters.AddWithValue("$device", cleanDevice);
            cmd.Parameters.AddWithValue("$created", stamp);
            cmd.Parameters.AddWithValue("$updated", stamp);
            cmd.ExecuteNonQuery();
        }

        return new AssistantSessionSummary(id, cleanTitle, cleanDevice, now, now, 0);
    }

    public AssistantSessionData? LoadSession(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return null;

        lock (_gate)
        {
            EnsureSchema();
            using var conn = Open();

            AssistantSessionSummary? summary = null;
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT id, title, device_name, created_at, updated_at
                    FROM sessions
                    WHERE id = $id;
                    """;
                cmd.Parameters.AddWithValue("$id", sessionId);
                using var reader = cmd.ExecuteReader();
                if (!reader.Read())
                    return null;
                summary = new AssistantSessionSummary(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    ParseTime(reader.GetString(3)),
                    ParseTime(reader.GetString(4)),
                    0);
            }

            var turns = new List<AssistantPersistedTurn>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT is_user, text, time_label, question, notice, query_trace, queried_at
                    FROM turns
                    WHERE session_id = $id
                    ORDER BY id ASC;
                    """;
                cmd.Parameters.AddWithValue("$id", sessionId);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    turns.Add(new AssistantPersistedTurn(
                        reader.GetInt32(0) != 0,
                        reader.GetString(1),
                        reader.GetString(2),
                        reader.GetString(3),
                        reader.GetString(4),
                        reader.GetString(5),
                        ParseTime(reader.GetString(6))));
                }
            }

            var transcript = new List<AssistantChatMessage>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT role, content, tool_calls_json, tool_call_id, name
                    FROM transcript_messages
                    WHERE session_id = $id
                    ORDER BY id ASC;
                    """;
                cmd.Parameters.AddWithValue("$id", sessionId);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var role = reader.GetString(0);
                    var content = reader.IsDBNull(1) ? null : reader.GetString(1);
                    var callsJson = reader.IsDBNull(2) ? null : reader.GetString(2);
                    var toolCallId = reader.IsDBNull(3) ? null : reader.GetString(3);
                    var name = reader.IsDBNull(4) ? null : reader.GetString(4);
                    IReadOnlyList<AssistantToolCall>? calls = string.IsNullOrEmpty(callsJson)
                        ? null
                        : JsonSerializer.Deserialize<List<AssistantToolCall>>(callsJson, JsonOptions);
                    transcript.Add(new AssistantChatMessage(role, content, calls, toolCallId, name));
                }
            }

            return new AssistantSessionData(summary with { TurnCount = turns.Count }, turns, transcript);
        }
    }

    public void SaveSessionState(
        string sessionId,
        string? title,
        string? deviceName,
        IReadOnlyList<AssistantPersistedTurn> turns,
        IReadOnlyList<AssistantChatMessage> transcript,
        DateTime now)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return;

        var cleanTitle = NormalizeTitle(title);
        var cleanDevice = (deviceName ?? "").Trim();
        var stamp = now.ToString("O");

        lock (_gate)
        {
            EnsureSchema();
            using var conn = Open();
            using var tx = conn.BeginTransaction();

            using (var upsert = conn.CreateCommand())
            {
                upsert.Transaction = tx;
                upsert.CommandText = """
                    INSERT INTO sessions (id, title, device_name, created_at, updated_at)
                    VALUES ($id, $title, $device, $stamp, $stamp)
                    ON CONFLICT(id) DO UPDATE SET
                        title = excluded.title,
                        device_name = CASE WHEN excluded.device_name <> '' THEN excluded.device_name ELSE sessions.device_name END,
                        updated_at = excluded.updated_at;
                    """;
                upsert.Parameters.AddWithValue("$id", sessionId);
                upsert.Parameters.AddWithValue("$title", cleanTitle);
                upsert.Parameters.AddWithValue("$device", cleanDevice);
                upsert.Parameters.AddWithValue("$stamp", stamp);
                upsert.ExecuteNonQuery();
            }

            using (var delTurns = conn.CreateCommand())
            {
                delTurns.Transaction = tx;
                delTurns.CommandText = "DELETE FROM turns WHERE session_id = $id;";
                delTurns.Parameters.AddWithValue("$id", sessionId);
                delTurns.ExecuteNonQuery();
            }

            foreach (var turn in turns)
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = """
                    INSERT INTO turns (session_id, is_user, text, time_label, question, notice, query_trace, queried_at)
                    VALUES ($sid, $isUser, $text, $timeLabel, $question, $notice, $trace, $queriedAt);
                    """;
                ins.Parameters.AddWithValue("$sid", sessionId);
                ins.Parameters.AddWithValue("$isUser", turn.IsUser ? 1 : 0);
                ins.Parameters.AddWithValue("$text", turn.Text ?? "");
                ins.Parameters.AddWithValue("$timeLabel", turn.TimeLabel ?? "");
                ins.Parameters.AddWithValue("$question", turn.Question ?? "");
                ins.Parameters.AddWithValue("$notice", turn.Notice ?? "");
                ins.Parameters.AddWithValue("$trace", turn.QueryTrace ?? "");
                ins.Parameters.AddWithValue("$queriedAt", turn.QueriedAt.ToString("O"));
                ins.ExecuteNonQuery();
            }

            using (var delTranscript = conn.CreateCommand())
            {
                delTranscript.Transaction = tx;
                delTranscript.CommandText = "DELETE FROM transcript_messages WHERE session_id = $id;";
                delTranscript.Parameters.AddWithValue("$id", sessionId);
                delTranscript.ExecuteNonQuery();
            }

            foreach (var msg in transcript)
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = """
                    INSERT INTO transcript_messages (session_id, role, content, tool_calls_json, tool_call_id, name)
                    VALUES ($sid, $role, $content, $calls, $callId, $name);
                    """;
                ins.Parameters.AddWithValue("$sid", sessionId);
                ins.Parameters.AddWithValue("$role", msg.Role);
                ins.Parameters.AddWithValue("$content", (object?)msg.Content ?? DBNull.Value);
                ins.Parameters.AddWithValue("$calls", msg.ToolCalls is { Count: > 0 }
                    ? JsonSerializer.Serialize(msg.ToolCalls, JsonOptions)
                    : DBNull.Value);
                ins.Parameters.AddWithValue("$callId", (object?)msg.ToolCallId ?? DBNull.Value);
                ins.Parameters.AddWithValue("$name", (object?)msg.Name ?? DBNull.Value);
                ins.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public void RenameSession(string sessionId, string newTitle, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return;

        lock (_gate)
        {
            EnsureSchema();
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE sessions SET title = $title, updated_at = $updated WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.Parameters.AddWithValue("$title", NormalizeTitle(newTitle));
            cmd.Parameters.AddWithValue("$updated", now.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteSession(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return;

        lock (_gate)
        {
            EnsureSchema();
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            foreach (var sql in new[]
                     {
                         "DELETE FROM turns WHERE session_id = $id;",
                         "DELETE FROM transcript_messages WHERE session_id = $id;",
                         "DELETE FROM sessions WHERE id = $id;",
                     })
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.Parameters.AddWithValue("$id", sessionId);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public static string NormalizeTitle(string? title)
    {
        var clean = (title ?? "").ReplaceLineEndings(" ").Trim();
        if (clean.Length == 0)
            return "新对话";
        return clean.Length <= MaxTitleLength ? clean : clean[..(MaxTitleLength - 1)] + "…";
    }

    private void EnsureSchema()
    {
        if (_initialized)
            return;
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = SchemaSql;
        cmd.ExecuteNonQuery();
        _initialized = true;
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    private static DateTime ParseTime(string value)
        => DateTime.TryParse(value, out var dt) ? dt : DateTime.Now;
}
