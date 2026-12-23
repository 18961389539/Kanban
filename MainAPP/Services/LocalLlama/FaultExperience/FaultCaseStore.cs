using System.Globalization;
using System.IO;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;
using Microsoft.Data.Sqlite;

namespace MainAPP.Services;

/// <summary>
/// 历史维修经验库存储：独立 SQLite 数据库 AI/repair_experience.db，
/// 表结构按 P1-02 设计：AI_FaultCases / AI_FaultEvidence / AI_RepairActions / AI_RepairResults /
/// AI_CaseFeedback / AI_CaseSimilarity / AI_KnowledgeVersion。
/// 所有案例按 customer_id 隔离；AI 自动生成的结论以 Pending 状态入库，只有验证恢复后的 Confirmed 案例参与正式经验统计。
/// </summary>
public sealed class FaultCaseStore
{
    private const string CaseColumns =
        "case_id, customer_id, device_id, device_name, device_model, incident_id, incident_signature, " +
        "first_out_alarm_id, first_out_alarm_name, alarm_names, status, source, is_ai_generated, " +
        "ai_suggested_cause, ai_confidence, ai_conclusion, suggestions, actual_cause, solution, " +
        "repair_duration_minutes, occurred_at, ended_at, created_at, updated_at, confirmed_at, confirmed_by, " +
        "knowledge_version, notes";

    private const string SchemaSql = """
        PRAGMA journal_mode = DELETE;
        CREATE TABLE IF NOT EXISTS AI_FaultCases (
            case_id TEXT PRIMARY KEY,
            customer_id TEXT NOT NULL,
            device_id TEXT NOT NULL DEFAULT '',
            device_name TEXT NOT NULL DEFAULT '',
            device_model TEXT NOT NULL DEFAULT '',
            incident_id TEXT NOT NULL DEFAULT '',
            incident_signature TEXT NOT NULL DEFAULT '',
            first_out_alarm_id TEXT NOT NULL DEFAULT '',
            first_out_alarm_name TEXT NOT NULL DEFAULT '',
            alarm_names TEXT NOT NULL DEFAULT '',
            status TEXT NOT NULL DEFAULT 'Pending',
            source TEXT NOT NULL DEFAULT 'Auto',
            is_ai_generated INTEGER NOT NULL DEFAULT 1,
            ai_suggested_cause TEXT NOT NULL DEFAULT '',
            ai_confidence REAL NOT NULL DEFAULT 0,
            ai_conclusion TEXT NOT NULL DEFAULT '',
            suggestions TEXT NOT NULL DEFAULT '',
            actual_cause TEXT NOT NULL DEFAULT '',
            solution TEXT NOT NULL DEFAULT '',
            repair_duration_minutes INTEGER NULL,
            occurred_at TEXT NOT NULL,
            ended_at TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            confirmed_at TEXT NOT NULL DEFAULT '',
            confirmed_by TEXT NOT NULL DEFAULT '',
            knowledge_version TEXT NOT NULL DEFAULT '',
            notes TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_ai_fault_cases_customer ON AI_FaultCases(customer_id, device_id, occurred_at);
        CREATE INDEX IF NOT EXISTS ix_ai_fault_cases_incident ON AI_FaultCases(customer_id, incident_id);
        CREATE TABLE IF NOT EXISTS AI_FaultEvidence (
            evidence_id INTEGER PRIMARY KEY AUTOINCREMENT,
            case_id TEXT NOT NULL,
            evidence_type TEXT NOT NULL,
            description TEXT NOT NULL,
            source TEXT NOT NULL DEFAULT '',
            observed_at TEXT NOT NULL DEFAULT '',
            value TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_ai_fault_evidence_case ON AI_FaultEvidence(case_id);
        CREATE TABLE IF NOT EXISTS AI_RepairActions (
            action_id INTEGER PRIMARY KEY AUTOINCREMENT,
            case_id TEXT NOT NULL,
            action TEXT NOT NULL,
            technician TEXT NOT NULL DEFAULT '',
            performed_at TEXT NOT NULL,
            duration_minutes INTEGER NULL,
            notes TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_ai_repair_actions_case ON AI_RepairActions(case_id);
        CREATE TABLE IF NOT EXISTS AI_RepairResults (
            result_id INTEGER PRIMARY KEY AUTOINCREMENT,
            case_id TEXT NOT NULL,
            actual_cause TEXT NOT NULL,
            solution TEXT NOT NULL,
            recovery_verified INTEGER NOT NULL DEFAULT 0,
            downtime_minutes INTEGER NULL,
            notes TEXT NOT NULL DEFAULT '',
            repaired_by TEXT NOT NULL DEFAULT '',
            repaired_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_ai_repair_results_case ON AI_RepairResults(case_id);
        CREATE TABLE IF NOT EXISTS AI_CaseFeedback (
            feedback_id INTEGER PRIMARY KEY AUTOINCREMENT,
            case_id TEXT NOT NULL,
            verdict TEXT NOT NULL,
            comment TEXT NOT NULL DEFAULT '',
            submitted_by TEXT NOT NULL DEFAULT '',
            submitted_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_ai_case_feedback_case ON AI_CaseFeedback(case_id);
        CREATE TABLE IF NOT EXISTS AI_CaseSimilarity (
            similarity_id INTEGER PRIMARY KEY AUTOINCREMENT,
            case_id TEXT NOT NULL,
            related_case_id TEXT NOT NULL,
            similarity REAL NOT NULL,
            device_match INTEGER NOT NULL DEFAULT 0,
            alarm_similarity REAL NOT NULL DEFAULT 0,
            reason TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_ai_case_similarity_case ON AI_CaseSimilarity(case_id);
        CREATE TABLE IF NOT EXISTS AI_KnowledgeVersion (
            version_id INTEGER PRIMARY KEY AUTOINCREMENT,
            version TEXT NOT NULL,
            kind TEXT NOT NULL,
            summary TEXT NOT NULL,
            case_count INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL
        );
        """;

    private readonly string _root;
    private readonly object _writeGate = new();

    public FaultCaseStore(AppSettings settings, string? dataRoot = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _root = Path.Combine(dataRoot ?? AppSettings.DataRoot, settings.ConfigDirectory, "AI");
        EnsureCreated();
    }

    public string RootDirectory => _root;

    public string DatabasePath => Path.Combine(_root, "repair_experience.db");

    public void EnsureCreated()
    {
        Directory.CreateDirectory(_root);
        using var connection = Open();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = SchemaSql;
            command.ExecuteNonQuery();
        }
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(*) FROM AI_KnowledgeVersion";
            var count = Convert.ToInt32(check.ExecuteScalar(), CultureInfo.InvariantCulture);
            if (count == 0)
            {
                using var insert = connection.CreateCommand();
                insert.CommandText = "INSERT INTO AI_KnowledgeVersion (version, kind, summary, case_count, created_at) VALUES (@version, @kind, @summary, 0, @at)";
                insert.Parameters.AddWithValue("@version", AssistantFaultExperienceVocabulary.VersionPrefix + "0001");
                insert.Parameters.AddWithValue("@kind", AssistantFaultExperienceVocabulary.VersionInitialKind);
                insert.Parameters.AddWithValue("@summary", AssistantFaultExperienceVocabulary.VersionInitialSummary);
                insert.Parameters.AddWithValue("@at", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
                insert.ExecuteNonQuery();
            }
        }
    }

    public void AddCase(
        FaultCaseRecord record,
        IReadOnlyList<FaultEvidenceRecord> evidence,
        IReadOnlyList<FaultSimilarityLink> links)
    {
        lock (_writeGate)
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO AI_FaultCases (case_id, customer_id, device_id, device_name, device_model, incident_id,
                        incident_signature, first_out_alarm_id, first_out_alarm_name, alarm_names, status, source,
                        is_ai_generated, ai_suggested_cause, ai_confidence, ai_conclusion, suggestions, actual_cause,
                        solution, repair_duration_minutes, occurred_at, ended_at, created_at, updated_at, confirmed_at,
                        confirmed_by, knowledge_version, notes)
                    VALUES (@caseId, @customerId, @deviceId, @deviceName, @deviceModel, @incidentId,
                        @incidentSignature, @firstOutAlarmId, @firstOutAlarmName, @alarmNames, @status, @source,
                        @isAiGenerated, @aiSuggestedCause, @aiConfidence, @aiConclusion, @suggestions, @actualCause,
                        @solution, @repairDurationMinutes, @occurredAt, @endedAt, @createdAt, @updatedAt, @confirmedAt,
                        @confirmedBy, @knowledgeVersion, @notes)
                    """;
                BindCase(command, record);
                command.ExecuteNonQuery();
            }

            foreach (var item in evidence)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO AI_FaultEvidence (case_id, evidence_type, description, source, observed_at, value)
                    VALUES (@caseId, @type, @description, @source, @observedAt, @value)
                    """;
                command.Parameters.AddWithValue("@caseId", item.CaseId);
                command.Parameters.AddWithValue("@type", item.Type.ToString());
                command.Parameters.AddWithValue("@description", item.Description);
                command.Parameters.AddWithValue("@source", item.Source);
                command.Parameters.AddWithValue("@observedAt", FormatTime(item.ObservedAt));
                command.Parameters.AddWithValue("@value", item.Value);
                command.ExecuteNonQuery();
            }

            foreach (var link in links)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO AI_CaseSimilarity (case_id, related_case_id, similarity, device_match, alarm_similarity, reason, created_at)
                    VALUES (@caseId, @relatedCaseId, @similarity, @deviceMatch, @alarmSimilarity, @reason, @createdAt)
                    """;
                command.Parameters.AddWithValue("@caseId", link.CaseId);
                command.Parameters.AddWithValue("@relatedCaseId", link.RelatedCaseId);
                command.Parameters.AddWithValue("@similarity", link.Similarity);
                command.Parameters.AddWithValue("@deviceMatch", link.DeviceMatch ? 1 : 0);
                command.Parameters.AddWithValue("@alarmSimilarity", link.AlarmSimilarity);
                command.Parameters.AddWithValue("@reason", link.Reason);
                command.Parameters.AddWithValue("@createdAt", link.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
    }

    public void UpdateCase(FaultCaseRecord record)
    {
        lock (_writeGate)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE AI_FaultCases SET
                    status = @status,
                    ai_suggested_cause = @aiSuggestedCause,
                    ai_confidence = @aiConfidence,
                    ai_conclusion = @aiConclusion,
                    suggestions = @suggestions,
                    actual_cause = @actualCause,
                    solution = @solution,
                    repair_duration_minutes = @repairDurationMinutes,
                    updated_at = @updatedAt,
                    confirmed_at = @confirmedAt,
                    confirmed_by = @confirmedBy,
                    knowledge_version = @knowledgeVersion,
                    notes = @notes
                WHERE case_id = @caseId AND customer_id = @customerId
                """;
            command.Parameters.AddWithValue("@status", record.Status.ToString());
            command.Parameters.AddWithValue("@aiSuggestedCause", record.AiSuggestedCause);
            command.Parameters.AddWithValue("@aiConfidence", record.AiConfidence);
            command.Parameters.AddWithValue("@aiConclusion", record.AiConclusion);
            command.Parameters.AddWithValue("@suggestions", record.Suggestions);
            command.Parameters.AddWithValue("@actualCause", record.ActualCause);
            command.Parameters.AddWithValue("@solution", record.Solution);
            command.Parameters.AddWithValue("@repairDurationMinutes", record.RepairDurationMinutes.HasValue ? record.RepairDurationMinutes.Value : DBNull.Value);
            command.Parameters.AddWithValue("@updatedAt", record.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@confirmedAt", FormatTime(record.ConfirmedAt));
            command.Parameters.AddWithValue("@confirmedBy", record.ConfirmedBy);
            command.Parameters.AddWithValue("@knowledgeVersion", record.KnowledgeVersion);
            command.Parameters.AddWithValue("@notes", record.Notes);
            command.Parameters.AddWithValue("@caseId", record.CaseId);
            command.Parameters.AddWithValue("@customerId", record.CustomerId);
            command.ExecuteNonQuery();
        }
    }

    public FaultCaseRecord? GetCase(string customerId, string caseId)
    {
        if (string.IsNullOrEmpty(customerId) || string.IsNullOrEmpty(caseId))
            return null;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {CaseColumns} FROM AI_FaultCases WHERE case_id = @caseId AND customer_id = @customerId";
        command.Parameters.AddWithValue("@caseId", caseId);
        command.Parameters.AddWithValue("@customerId", customerId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadCase(reader) : null;
    }

    public FaultCaseRecord? FindByIncident(string customerId, string incidentId)
    {
        if (string.IsNullOrEmpty(customerId) || string.IsNullOrEmpty(incidentId))
            return null;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {CaseColumns} FROM AI_FaultCases WHERE customer_id = @customerId AND incident_id = @incidentId ORDER BY created_at ASC LIMIT 1";
        command.Parameters.AddWithValue("@customerId", customerId);
        command.Parameters.AddWithValue("@incidentId", incidentId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadCase(reader) : null;
    }

    public IReadOnlyList<FaultCaseRecord> QueryCases(
        string customerId,
        string? device = null,
        FaultCaseStatus? status = null,
        DateTime? from = null,
        DateTime? to = null,
        int limit = 200)
    {
        if (string.IsNullOrEmpty(customerId))
            return [];
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {CaseColumns}
            FROM AI_FaultCases
            WHERE customer_id = @customerId
              AND (@device = '' OR device_id = @device OR device_name LIKE @deviceLike ESCAPE '\')
              AND (@status = '' OR status = @status)
              AND (@from = '' OR occurred_at >= @from)
              AND (@to = '' OR occurred_at <= @to)
            ORDER BY occurred_at DESC, case_id DESC
            LIMIT @limit
            """;
        var deviceText = (device ?? "").Trim();
        command.Parameters.AddWithValue("@customerId", customerId);
        command.Parameters.AddWithValue("@device", deviceText);
        command.Parameters.AddWithValue("@deviceLike", LikePattern(deviceText));
        command.Parameters.AddWithValue("@status", status.HasValue ? status.Value.ToString() : "");
        command.Parameters.AddWithValue("@from", from.HasValue ? from.Value.ToString("O", CultureInfo.InvariantCulture) : "");
        command.Parameters.AddWithValue("@to", to.HasValue ? to.Value.ToString("O", CultureInfo.InvariantCulture) : "");
        command.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 1000));
        var cases = new List<FaultCaseRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            cases.Add(ReadCase(reader));
        return cases;
    }

    public int CountCases(string customerId, FaultCaseStatus? status = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM AI_FaultCases WHERE customer_id = @customerId AND (@status = '' OR status = @status)";
        command.Parameters.AddWithValue("@customerId", customerId);
        command.Parameters.AddWithValue("@status", status.HasValue ? status.Value.ToString() : "");
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public IReadOnlyList<FaultEvidenceRecord> GetEvidence(string caseId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT evidence_id, case_id, evidence_type, description, source, observed_at, value FROM AI_FaultEvidence WHERE case_id = @caseId ORDER BY evidence_id";
        command.Parameters.AddWithValue("@caseId", caseId ?? "");
        var items = new List<FaultEvidenceRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            Enum.TryParse<FaultEvidenceType>(reader.GetString(2), ignoreCase: true, out var type);
            items.Add(new FaultEvidenceRecord
            {
                Id = reader.GetInt64(0),
                CaseId = reader.GetString(1),
                Type = type,
                Description = reader.GetString(3),
                Source = reader.IsDBNull(4) ? "" : reader.GetString(4),
                ObservedAt = ParseNullableTime(reader.IsDBNull(5) ? "" : reader.GetString(5)),
                Value = reader.IsDBNull(6) ? "" : reader.GetString(6),
            });
        }
        return items;
    }

    public IReadOnlyList<FaultSimilarityLink> GetSimilarityLinks(string caseId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT similarity_id, case_id, related_case_id, similarity, device_match, alarm_similarity, reason, created_at FROM AI_CaseSimilarity WHERE case_id = @caseId ORDER BY similarity DESC";
        command.Parameters.AddWithValue("@caseId", caseId ?? "");
        var items = new List<FaultSimilarityLink>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            items.Add(new FaultSimilarityLink
            {
                Id = reader.GetInt64(0),
                CaseId = reader.GetString(1),
                RelatedCaseId = reader.GetString(2),
                Similarity = reader.GetDouble(3),
                DeviceMatch = reader.GetInt32(4) != 0,
                AlarmSimilarity = reader.GetDouble(5),
                Reason = reader.IsDBNull(6) ? "" : reader.GetString(6),
                CreatedAt = ParseTime(reader.IsDBNull(7) ? "" : reader.GetString(7)),
            });
        }
        return items;
    }

    public FaultRepairActionRecord AddRepairAction(FaultRepairActionRecord record)
    {
        lock (_writeGate)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO AI_RepairActions (case_id, action, technician, performed_at, duration_minutes, notes)
                VALUES (@caseId, @action, @technician, @performedAt, @durationMinutes, @notes);
                SELECT last_insert_rowid();
                """;
            command.Parameters.AddWithValue("@caseId", record.CaseId);
            command.Parameters.AddWithValue("@action", record.Action);
            command.Parameters.AddWithValue("@technician", record.Technician);
            command.Parameters.AddWithValue("@performedAt", record.PerformedAt.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@durationMinutes", record.DurationMinutes.HasValue ? record.DurationMinutes.Value : DBNull.Value);
            command.Parameters.AddWithValue("@notes", record.Notes);
            var id = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            return record with { Id = id };
        }
    }

    public IReadOnlyList<FaultRepairActionRecord> GetRepairActions(string caseId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT action_id, case_id, action, technician, performed_at, duration_minutes, notes FROM AI_RepairActions WHERE case_id = @caseId ORDER BY action_id";
        command.Parameters.AddWithValue("@caseId", caseId ?? "");
        var items = new List<FaultRepairActionRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            items.Add(new FaultRepairActionRecord
            {
                Id = reader.GetInt64(0),
                CaseId = reader.GetString(1),
                Action = reader.GetString(2),
                Technician = reader.IsDBNull(3) ? "" : reader.GetString(3),
                PerformedAt = ParseTime(reader.IsDBNull(4) ? "" : reader.GetString(4)),
                DurationMinutes = reader.IsDBNull(5) ? null : reader.GetInt32(5),
                Notes = reader.IsDBNull(6) ? "" : reader.GetString(6),
            });
        }
        return items;
    }

    public FaultRepairResultRecord AddRepairResult(FaultRepairResultRecord record)
    {
        lock (_writeGate)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO AI_RepairResults (case_id, actual_cause, solution, recovery_verified, downtime_minutes, notes, repaired_by, repaired_at)
                VALUES (@caseId, @actualCause, @solution, @recoveryVerified, @downtimeMinutes, @notes, @repairedBy, @repairedAt);
                SELECT last_insert_rowid();
                """;
            command.Parameters.AddWithValue("@caseId", record.CaseId);
            command.Parameters.AddWithValue("@actualCause", record.ActualCause);
            command.Parameters.AddWithValue("@solution", record.Solution);
            command.Parameters.AddWithValue("@recoveryVerified", record.RecoveryVerified ? 1 : 0);
            command.Parameters.AddWithValue("@downtimeMinutes", record.DowntimeMinutes.HasValue ? record.DowntimeMinutes.Value : DBNull.Value);
            command.Parameters.AddWithValue("@notes", record.Notes);
            command.Parameters.AddWithValue("@repairedBy", record.RepairedBy);
            command.Parameters.AddWithValue("@repairedAt", record.RepairedAt.ToString("O", CultureInfo.InvariantCulture));
            var id = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            return record with { Id = id };
        }
    }

    public IReadOnlyList<FaultRepairResultRecord> GetRepairResults(string caseId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT result_id, case_id, actual_cause, solution, recovery_verified, downtime_minutes, notes, repaired_by, repaired_at FROM AI_RepairResults WHERE case_id = @caseId ORDER BY result_id";
        command.Parameters.AddWithValue("@caseId", caseId ?? "");
        var items = new List<FaultRepairResultRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            items.Add(new FaultRepairResultRecord
            {
                Id = reader.GetInt64(0),
                CaseId = reader.GetString(1),
                ActualCause = reader.GetString(2),
                Solution = reader.GetString(3),
                RecoveryVerified = reader.GetInt32(4) != 0,
                DowntimeMinutes = reader.IsDBNull(5) ? null : reader.GetInt32(5),
                Notes = reader.IsDBNull(6) ? "" : reader.GetString(6),
                RepairedBy = reader.IsDBNull(7) ? "" : reader.GetString(7),
                RepairedAt = ParseTime(reader.IsDBNull(8) ? "" : reader.GetString(8)),
            });
        }
        return items;
    }

    public FaultCaseFeedbackRecord AddFeedback(FaultCaseFeedbackRecord record)
    {
        lock (_writeGate)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO AI_CaseFeedback (case_id, verdict, comment, submitted_by, submitted_at)
                VALUES (@caseId, @verdict, @comment, @submittedBy, @submittedAt);
                SELECT last_insert_rowid();
                """;
            command.Parameters.AddWithValue("@caseId", record.CaseId);
            command.Parameters.AddWithValue("@verdict", record.Verdict.ToString());
            command.Parameters.AddWithValue("@comment", record.Comment);
            command.Parameters.AddWithValue("@submittedBy", record.SubmittedBy);
            command.Parameters.AddWithValue("@submittedAt", record.SubmittedAt.ToString("O", CultureInfo.InvariantCulture));
            var id = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            return record with { Id = id };
        }
    }

    public IReadOnlyList<FaultCaseFeedbackRecord> GetFeedback(string caseId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT feedback_id, case_id, verdict, comment, submitted_by, submitted_at FROM AI_CaseFeedback WHERE case_id = @caseId ORDER BY feedback_id";
        command.Parameters.AddWithValue("@caseId", caseId ?? "");
        var items = new List<FaultCaseFeedbackRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            Enum.TryParse<CaseFeedbackVerdict>(reader.GetString(2), ignoreCase: true, out var verdict);
            items.Add(new FaultCaseFeedbackRecord
            {
                Id = reader.GetInt64(0),
                CaseId = reader.GetString(1),
                Verdict = verdict,
                Comment = reader.IsDBNull(3) ? "" : reader.GetString(3),
                SubmittedBy = reader.IsDBNull(4) ? "" : reader.GetString(4),
                SubmittedAt = ParseTime(reader.IsDBNull(5) ? "" : reader.GetString(5)),
            });
        }
        return items;
    }

    public string CurrentKnowledgeVersion()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT version FROM AI_KnowledgeVersion ORDER BY version_id DESC LIMIT 1";
        var value = command.ExecuteScalar() as string;
        return string.IsNullOrWhiteSpace(value)
            ? AssistantFaultExperienceVocabulary.VersionPrefix + "0001"
            : value;
    }

    public IReadOnlyList<FaultKnowledgeVersionRecord> GetKnowledgeVersions()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT version_id, version, kind, summary, case_count, created_at FROM AI_KnowledgeVersion ORDER BY version_id";
        var items = new List<FaultKnowledgeVersionRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            items.Add(new FaultKnowledgeVersionRecord
            {
                Id = reader.GetInt64(0),
                Version = reader.GetString(1),
                Kind = reader.GetString(2),
                Summary = reader.GetString(3),
                CaseCount = reader.GetInt32(4),
                CreatedAt = ParseTime(reader.GetString(5)),
            });
        }
        return items;
    }

    /// <summary>经验知识版本 +1（确认正式案例时调用），返回新版本号（KV-0002…）。</summary>
    public string BumpKnowledgeVersion(string kind, string summary, int caseCount, DateTime now)
    {
        lock (_writeGate)
        {
            var current = CurrentKnowledgeVersion();
            var number = 1;
            var prefix = AssistantFaultExperienceVocabulary.VersionPrefix;
            if (current.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(current[prefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                number = parsed;
            var next = string.Format(CultureInfo.InvariantCulture, AssistantFaultExperienceVocabulary.VersionFormat, number + 1);
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO AI_KnowledgeVersion (version, kind, summary, case_count, created_at) VALUES (@version, @kind, @summary, @caseCount, @createdAt)";
            command.Parameters.AddWithValue("@version", next);
            command.Parameters.AddWithValue("@kind", kind);
            command.Parameters.AddWithValue("@summary", summary);
            command.Parameters.AddWithValue("@caseCount", caseCount);
            command.Parameters.AddWithValue("@createdAt", now.ToString("O", CultureInfo.InvariantCulture));
            command.ExecuteNonQuery();
            return next;
        }
    }

    private SqliteConnection Open()
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        };
        var connection = new SqliteConnection(builder.ConnectionString);
        connection.Open();
        return connection;
    }

    private static void BindCase(SqliteCommand command, FaultCaseRecord record)
    {
        command.Parameters.AddWithValue("@caseId", record.CaseId);
        command.Parameters.AddWithValue("@customerId", record.CustomerId);
        command.Parameters.AddWithValue("@deviceId", record.DeviceId);
        command.Parameters.AddWithValue("@deviceName", record.DeviceName);
        command.Parameters.AddWithValue("@deviceModel", record.DeviceModel);
        command.Parameters.AddWithValue("@incidentId", record.IncidentId);
        command.Parameters.AddWithValue("@incidentSignature", record.IncidentSignature);
        command.Parameters.AddWithValue("@firstOutAlarmId", record.FirstOutAlarmId);
        command.Parameters.AddWithValue("@firstOutAlarmName", record.FirstOutAlarmName);
        command.Parameters.AddWithValue("@alarmNames", record.AlarmNames);
        command.Parameters.AddWithValue("@status", record.Status.ToString());
        command.Parameters.AddWithValue("@source", record.Source);
        command.Parameters.AddWithValue("@isAiGenerated", record.IsAiGenerated ? 1 : 0);
        command.Parameters.AddWithValue("@aiSuggestedCause", record.AiSuggestedCause);
        command.Parameters.AddWithValue("@aiConfidence", record.AiConfidence);
        command.Parameters.AddWithValue("@aiConclusion", record.AiConclusion);
        command.Parameters.AddWithValue("@suggestions", record.Suggestions);
        command.Parameters.AddWithValue("@actualCause", record.ActualCause);
        command.Parameters.AddWithValue("@solution", record.Solution);
        command.Parameters.AddWithValue("@repairDurationMinutes", record.RepairDurationMinutes.HasValue ? record.RepairDurationMinutes.Value : DBNull.Value);
        command.Parameters.AddWithValue("@occurredAt", record.OccurredAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@endedAt", record.EndedAt == default ? "" : record.EndedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@createdAt", record.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@updatedAt", record.UpdatedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@confirmedAt", FormatTime(record.ConfirmedAt));
        command.Parameters.AddWithValue("@confirmedBy", record.ConfirmedBy);
        command.Parameters.AddWithValue("@knowledgeVersion", record.KnowledgeVersion);
        command.Parameters.AddWithValue("@notes", record.Notes);
    }

    private static FaultCaseRecord ReadCase(SqliteDataReader reader)
    {
        var statusText = reader.IsDBNull(10) ? "" : reader.GetString(10);
        Enum.TryParse<FaultCaseStatus>(statusText, ignoreCase: true, out var status);
        return new FaultCaseRecord
        {
            CaseId = reader.GetString(0),
            CustomerId = reader.GetString(1),
            DeviceId = reader.IsDBNull(2) ? "" : reader.GetString(2),
            DeviceName = reader.IsDBNull(3) ? "" : reader.GetString(3),
            DeviceModel = reader.IsDBNull(4) ? "" : reader.GetString(4),
            IncidentId = reader.IsDBNull(5) ? "" : reader.GetString(5),
            IncidentSignature = reader.IsDBNull(6) ? "" : reader.GetString(6),
            FirstOutAlarmId = reader.IsDBNull(7) ? "" : reader.GetString(7),
            FirstOutAlarmName = reader.IsDBNull(8) ? "" : reader.GetString(8),
            AlarmNames = reader.IsDBNull(9) ? "" : reader.GetString(9),
            Status = status,
            Source = reader.IsDBNull(11) ? "" : reader.GetString(11),
            IsAiGenerated = !reader.IsDBNull(12) && reader.GetInt32(12) != 0,
            AiSuggestedCause = reader.IsDBNull(13) ? "" : reader.GetString(13),
            AiConfidence = reader.IsDBNull(14) ? 0 : reader.GetDouble(14),
            AiConclusion = reader.IsDBNull(15) ? "" : reader.GetString(15),
            Suggestions = reader.IsDBNull(16) ? "" : reader.GetString(16),
            ActualCause = reader.IsDBNull(17) ? "" : reader.GetString(17),
            Solution = reader.IsDBNull(18) ? "" : reader.GetString(18),
            RepairDurationMinutes = reader.IsDBNull(19) ? null : reader.GetInt32(19),
            OccurredAt = ParseTime(reader.IsDBNull(20) ? "" : reader.GetString(20)),
            EndedAt = ParseOptionalTime(reader.IsDBNull(21) ? "" : reader.GetString(21)),
            CreatedAt = ParseTime(reader.IsDBNull(22) ? "" : reader.GetString(22)),
            UpdatedAt = ParseTime(reader.IsDBNull(23) ? "" : reader.GetString(23)),
            ConfirmedAt = ParseNullableTime(reader.IsDBNull(24) ? "" : reader.GetString(24)),
            ConfirmedBy = reader.IsDBNull(25) ? "" : reader.GetString(25),
            KnowledgeVersion = reader.IsDBNull(26) ? "" : reader.GetString(26),
            Notes = reader.IsDBNull(27) ? "" : reader.GetString(27),
        };
    }

    private static string LikePattern(string? value)
    {
        var escaped = (value ?? "").Trim()
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
        return "%" + escaped + "%";
    }

    private static string FormatTime(DateTime? time)
        => time.HasValue && time.Value != default ? time.Value.ToString("O", CultureInfo.InvariantCulture) : "";

    private static DateTime ParseTime(string text)
        => DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value)
            ? value
            : default;

    private static DateTime? ParseNullableTime(string text)
        => DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value)
            ? value
            : null;

    private static DateTime ParseOptionalTime(string text)
        => DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value)
            ? value
            : default;
}
