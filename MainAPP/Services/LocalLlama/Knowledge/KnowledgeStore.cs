using System.Globalization;
using System.IO;
using Kanban.Collector.Core.Services;
using Microsoft.Data.Sqlite;

namespace MainAPP.Services;

/// <summary>
/// 设备知识库存储：独立目录 AI/ 下的 knowledge.db（SQLite FTS5 全文索引）、documents/（原件副本）、
/// indexes/（索引清单）、attachments/（附件），全部本地文件，不依赖网络。
/// 所有表都带 customer_id，读写删都强制带客户编号，不同客户的资料严格隔离。
/// </summary>
public sealed class KnowledgeStore
{
    private const string DocumentColumns =
        "id, customer_id, title, file_name, format, doc_type, device_name, device_model, version, " +
        "page_count, chunk_count, size_bytes, checksum, source_path, stored_path, imported_at, imported_by";

    private const string DocumentColumnsAliased =
        "d.id, d.customer_id, d.title, d.file_name, d.format, d.doc_type, d.device_name, d.device_model, d.version, " +
        "d.page_count, d.chunk_count, d.size_bytes, d.checksum, d.source_path, d.stored_path, d.imported_at, d.imported_by";

    private const string SchemaSql = """
        PRAGMA journal_mode = DELETE;
        CREATE TABLE IF NOT EXISTS documents (
            id TEXT PRIMARY KEY,
            customer_id TEXT NOT NULL,
            title TEXT NOT NULL,
            file_name TEXT NOT NULL,
            format TEXT NOT NULL,
            doc_type TEXT NOT NULL,
            device_name TEXT NOT NULL DEFAULT '',
            device_model TEXT NOT NULL DEFAULT '',
            version TEXT NOT NULL DEFAULT '',
            page_count INTEGER NOT NULL DEFAULT 0,
            chunk_count INTEGER NOT NULL DEFAULT 0,
            size_bytes INTEGER NOT NULL DEFAULT 0,
            checksum TEXT NOT NULL DEFAULT '',
            source_path TEXT NOT NULL DEFAULT '',
            stored_path TEXT NOT NULL DEFAULT '',
            imported_at TEXT NOT NULL,
            imported_by TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_documents_customer ON documents(customer_id, device_name, device_model, version);
        CREATE TABLE IF NOT EXISTS chunks (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            document_id TEXT NOT NULL,
            customer_id TEXT NOT NULL,
            chunk_index INTEGER NOT NULL,
            page_number INTEGER NULL,
            section TEXT NOT NULL DEFAULT '',
            content TEXT NOT NULL,
            device_name TEXT NOT NULL DEFAULT '',
            device_model TEXT NOT NULL DEFAULT '',
            version TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_chunks_document ON chunks(document_id);
        CREATE INDEX IF NOT EXISTS ix_chunks_customer ON chunks(customer_id);
        CREATE VIRTUAL TABLE IF NOT EXISTS chunks_fts USING fts5(
            title,
            section,
            device,
            model,
            version,
            body,
            tokenize = 'unicode61 remove_diacritics 2'
        );
        CREATE TABLE IF NOT EXISTS chunk_embeddings (
            chunk_id INTEGER PRIMARY KEY,
            model TEXT NOT NULL,
            dimensions INTEGER NOT NULL,
            vector_blob BLOB NOT NULL
        );
        """;

    private const string SearchFrom = """
        FROM chunks_fts
        JOIN chunks c ON c.id = chunks_fts.rowid
        JOIN documents d ON d.id = c.document_id AND d.customer_id = c.customer_id
        WHERE chunks_fts MATCH @match
          AND c.customer_id = @customer
          AND (@device = '' OR d.device_name LIKE @deviceLike ESCAPE '\')
          AND (@model = '' OR d.device_model LIKE @modelLike ESCAPE '\')
          AND (@version = '' OR d.version LIKE @versionLike ESCAPE '\')
          AND (@docType = '' OR d.doc_type = @docType)
        """;

    private readonly string _root;
    private readonly object _writeGate = new();

    public KnowledgeStore(AppSettings settings, string? dataRoot = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _root = Path.Combine(dataRoot ?? AppSettings.DataRoot, settings.ConfigDirectory, "AI");
        EnsureCreated();
    }

    public string RootDirectory => _root;

    public string DatabasePath => Path.Combine(_root, "knowledge.db");

    public string DocumentsDirectory => Path.Combine(_root, "documents");

    public string IndexesDirectory => Path.Combine(_root, "indexes");

    public string AttachmentsDirectory => Path.Combine(_root, "attachments");

    public void EnsureCreated()
    {
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(DocumentsDirectory);
        Directory.CreateDirectory(IndexesDirectory);
        Directory.CreateDirectory(AttachmentsDirectory);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = SchemaSql;
        command.ExecuteNonQuery();
    }

    public void AddDocument(KnowledgeDocumentInfo info, IReadOnlyList<KnowledgeChunkDraft> chunks)
    {
        lock (_writeGate)
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO documents (id, customer_id, title, file_name, format, doc_type, device_name, device_model,
                        version, page_count, chunk_count, size_bytes, checksum, source_path, stored_path, imported_at, imported_by)
                    VALUES (@id, @customer, @title, @fileName, @format, @docType, @device, @model,
                        @version, @pageCount, @chunkCount, @sizeBytes, @checksum, @sourcePath, @storedPath, @importedAt, @importedBy)
                    """;
                command.Parameters.AddWithValue("@id", info.Id);
                command.Parameters.AddWithValue("@customer", info.CustomerId);
                command.Parameters.AddWithValue("@title", info.Title);
                command.Parameters.AddWithValue("@fileName", info.FileName);
                command.Parameters.AddWithValue("@format", info.Format.ToString());
                command.Parameters.AddWithValue("@docType", info.DocType.ToString());
                command.Parameters.AddWithValue("@device", info.DeviceName);
                command.Parameters.AddWithValue("@model", info.DeviceModel);
                command.Parameters.AddWithValue("@version", info.Version);
                command.Parameters.AddWithValue("@pageCount", info.PageCount);
                command.Parameters.AddWithValue("@chunkCount", chunks.Count);
                command.Parameters.AddWithValue("@sizeBytes", info.SizeBytes);
                command.Parameters.AddWithValue("@checksum", info.Checksum);
                command.Parameters.AddWithValue("@sourcePath", info.SourcePath);
                command.Parameters.AddWithValue("@storedPath", info.StoredPath);
                command.Parameters.AddWithValue("@importedAt", info.ImportedAt.ToString("O", CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@importedBy", info.ImportedBy);
                command.ExecuteNonQuery();
            }

            var deviceTokens = CjkTokenizer.Tokenize(info.DeviceName);
            var modelTokens = CjkTokenizer.Tokenize(info.DeviceModel);
            var versionTokens = CjkTokenizer.Tokenize(info.Version);
            for (var position = 0; position < chunks.Count; position++)
            {
                var chunk = chunks[position];
                // 标题与文件名只在第一段建立索引：既支持按标题 / 文件名检索，又不会让同一文档的每一段都命中标题词。
                var titleTokens = position == 0 ? CjkTokenizer.Tokenize(info.Title + " " + info.FileName) : "";
                long chunkId;
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = """
                        INSERT INTO chunks (document_id, customer_id, chunk_index, page_number, section, content, device_name, device_model, version)
                        VALUES (@documentId, @customer, @chunkIndex, @pageNumber, @section, @content, @device, @model, @version)
                        """;
                    command.Parameters.AddWithValue("@documentId", info.Id);
                    command.Parameters.AddWithValue("@customer", info.CustomerId);
                    command.Parameters.AddWithValue("@chunkIndex", chunk.ChunkIndex);
                    command.Parameters.AddWithValue("@pageNumber", chunk.PageNumber.HasValue ? chunk.PageNumber.Value : DBNull.Value);
                    command.Parameters.AddWithValue("@section", chunk.Section);
                    command.Parameters.AddWithValue("@content", chunk.Content);
                    command.Parameters.AddWithValue("@device", info.DeviceName);
                    command.Parameters.AddWithValue("@model", info.DeviceModel);
                    command.Parameters.AddWithValue("@version", info.Version);
                    command.ExecuteNonQuery();
                    command.Parameters.Clear();
                    command.CommandText = "SELECT last_insert_rowid()";
                    chunkId = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
                }

                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = """
                        INSERT INTO chunks_fts (rowid, title, section, device, model, version, body)
                        VALUES (@rowid, @title, @section, @device, @model, @version, @body)
                        """;
                    command.Parameters.AddWithValue("@rowid", chunkId);
                    command.Parameters.AddWithValue("@title", titleTokens);
                    command.Parameters.AddWithValue("@section", CjkTokenizer.Tokenize(chunk.Section));
                    command.Parameters.AddWithValue("@device", deviceTokens);
                    command.Parameters.AddWithValue("@model", modelTokens);
                    command.Parameters.AddWithValue("@version", versionTokens);
                    command.Parameters.AddWithValue("@body", CjkTokenizer.Tokenize(chunk.Content));
                    command.ExecuteNonQuery();
                }
            }
            transaction.Commit();
        }
    }

    /// <summary>同步删除文档及其全部索引片段（同一事务内删除 chunks_fts / chunks / documents），返回删除的片段数。</summary>
    public int DeleteDocument(string customerId, string documentId)
    {
        if (string.IsNullOrEmpty(customerId) || string.IsNullOrEmpty(documentId))
            return 0;
        lock (_writeGate)
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            int chunkCount;
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT COUNT(*) FROM chunks WHERE document_id = @doc AND customer_id = @customer";
                command.Parameters.AddWithValue("@doc", documentId);
                command.Parameters.AddWithValue("@customer", customerId);
                chunkCount = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            }

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "DELETE FROM chunks_fts WHERE rowid IN (SELECT id FROM chunks WHERE document_id = @doc AND customer_id = @customer)";
                command.Parameters.AddWithValue("@doc", documentId);
                command.Parameters.AddWithValue("@customer", customerId);
                command.ExecuteNonQuery();
            }

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "DELETE FROM chunks WHERE document_id = @doc AND customer_id = @customer";
                command.Parameters.AddWithValue("@doc", documentId);
                command.Parameters.AddWithValue("@customer", customerId);
                command.ExecuteNonQuery();
            }

            int removedDocuments;
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "DELETE FROM documents WHERE id = @doc AND customer_id = @customer";
                command.Parameters.AddWithValue("@doc", documentId);
                command.Parameters.AddWithValue("@customer", customerId);
                removedDocuments = command.ExecuteNonQuery();
            }

            transaction.Commit();
            return removedDocuments > 0 ? chunkCount : 0;
        }
    }

    public IReadOnlyList<KnowledgeDocumentInfo> QueryDocuments(
        string customerId,
        string? device = null,
        string? model = null,
        string? version = null,
        KnowledgeDocType? docType = null)
    {
        if (string.IsNullOrEmpty(customerId))
            return [];
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {DocumentColumns}
            FROM documents
            WHERE customer_id = @customer
              AND (@device = '' OR device_name LIKE @deviceLike ESCAPE '\')
              AND (@model = '' OR device_model LIKE @modelLike ESCAPE '\')
              AND (@version = '' OR version LIKE @versionLike ESCAPE '\')
              AND (@docType = '' OR doc_type = @docType)
            ORDER BY imported_at DESC, title ASC
            """;
        AddFilterParameters(command, customerId, device, model, version, docType);
        var documents = new List<KnowledgeDocumentInfo>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            documents.Add(ReadDocument(reader, 0));
        return documents;
    }

    public KnowledgeDocumentInfo? GetDocument(string customerId, string documentId)
    {
        if (string.IsNullOrEmpty(customerId) || string.IsNullOrEmpty(documentId))
            return null;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {DocumentColumns} FROM documents WHERE id = @id AND customer_id = @customer";
        command.Parameters.AddWithValue("@id", documentId);
        command.Parameters.AddWithValue("@customer", customerId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadDocument(reader, 0) : null;
    }

    public KnowledgeDocumentInfo? FindByChecksum(string customerId, string checksum)
    {
        if (string.IsNullOrEmpty(customerId) || string.IsNullOrEmpty(checksum))
            return null;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {DocumentColumns} FROM documents WHERE checksum = @checksum AND customer_id = @customer LIMIT 1";
        command.Parameters.AddWithValue("@checksum", checksum);
        command.Parameters.AddWithValue("@customer", customerId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadDocument(reader, 0) : null;
    }

    public IReadOnlyList<KnowledgeSearchHit> Search(KnowledgeSearchRequest request, out int totalMatches)
    {
        totalMatches = 0;
        var customer = request.CustomerId ?? "";
        if (customer.Length == 0)
            return [];
        var match = CjkTokenizer.BuildMatchQuery(request.Query);
        if (match == null)
            return [];
        var limit = Math.Clamp(request.Limit <= 0 ? 5 : request.Limit, 1, 20);
        var device = (request.Device ?? "").Trim();
        var model = (request.Model ?? "").Trim();
        var version = (request.Version ?? "").Trim();
        var docType = request.DocType.HasValue && request.DocType.Value != KnowledgeDocType.Other
            ? request.DocType.Value.ToString()
            : "";

        using var connection = Open();
        using (var countCommand = connection.CreateCommand())
        {
            countCommand.CommandText = "SELECT COUNT(*) " + SearchFrom;
            AddSearchParameters(countCommand, match, customer, device, model, version, docType);
            totalMatches = Convert.ToInt32(countCommand.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        if (totalMatches == 0)
            return [];

        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT c.id, c.chunk_index, c.page_number, c.section, c.content,
                   bm25(chunks_fts, 4.0, 2.0, 1.0, 1.0, 0.5, 1.0) AS rank,
                   {DocumentColumnsAliased}
            {SearchFrom}
            ORDER BY rank
            LIMIT @limit
            """;
        AddSearchParameters(command, match, customer, device, model, version, docType);
        command.Parameters.AddWithValue("@limit", limit);
        var hits = new List<KnowledgeSearchHit>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var document = ReadDocument(reader, 6);
            hits.Add(new KnowledgeSearchHit(
                document,
                reader.GetInt64(0),
                reader.GetInt32(1),
                reader.IsDBNull(2) ? null : reader.GetInt32(2),
                reader.IsDBNull(3) ? "" : reader.GetString(3),
                reader.IsDBNull(4) ? "" : reader.GetString(4),
                "",
                -reader.GetDouble(5)));
        }
        return hits;
    }

    public IReadOnlyList<(long ChunkId, string Content)> GetChunksForEmbedding(string customerId, string? documentId = null)
    {
        if (string.IsNullOrEmpty(customerId))
            return [];

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.id, c.content
            FROM chunks c
            LEFT JOIN chunk_embeddings e ON e.chunk_id = c.id
            WHERE c.customer_id = @customer
              AND (@doc = '' OR c.document_id = @doc)
              AND e.chunk_id IS NULL
            ORDER BY c.id;
            """;
        command.Parameters.AddWithValue("@customer", customerId);
        command.Parameters.AddWithValue("@doc", (documentId ?? "").Trim());
        var list = new List<(long, string)>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            list.Add((reader.GetInt64(0), reader.IsDBNull(1) ? "" : reader.GetString(1)));
        return list;
    }

    public void SaveChunkEmbeddings(IReadOnlyList<(long ChunkId, float[] Vector)> items, string model)
    {
        if (items.Count == 0)
            return;
        var cleanModel = (model ?? "").Trim();

        lock (_writeGate)
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            foreach (var (chunkId, vector) in items)
            {
                if (vector.Length == 0)
                    continue;
                var blob = new byte[vector.Length * sizeof(float)];
                Buffer.BlockCopy(vector, 0, blob, 0, blob.Length);
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO chunk_embeddings (chunk_id, model, dimensions, vector_blob)
                    VALUES (@id, @model, @dim, @blob)
                    ON CONFLICT(chunk_id) DO UPDATE SET
                        model = excluded.model,
                        dimensions = excluded.dimensions,
                        vector_blob = excluded.vector_blob;
                    """;
                command.Parameters.AddWithValue("@id", chunkId);
                command.Parameters.AddWithValue("@model", cleanModel);
                command.Parameters.AddWithValue("@dim", vector.Length);
                command.Parameters.AddWithValue("@blob", blob);
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
    }

    public IReadOnlyList<KnowledgeSearchHit> SearchVector(KnowledgeSearchRequest request, float[] queryVector, int topK = 10)
    {
        var customer = request.CustomerId ?? "";
        if (customer.Length == 0 || queryVector.Length == 0)
            return [];

        var limit = Math.Clamp(topK <= 0 ? 10 : topK, 1, 50);
        var device = (request.Device ?? "").Trim();
        var model = (request.Model ?? "").Trim();
        var version = (request.Version ?? "").Trim();
        var docType = request.DocType.HasValue && request.DocType.Value != KnowledgeDocType.Other
            ? request.DocType.Value.ToString()
            : "";

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT c.id, c.chunk_index, c.page_number, c.section, c.content,
                   e.dimensions, e.vector_blob,
                   {DocumentColumnsAliased}
            FROM chunk_embeddings e
            JOIN chunks c ON c.id = e.chunk_id
            JOIN documents d ON d.id = c.document_id AND d.customer_id = c.customer_id
            WHERE c.customer_id = @customer
              AND (@device = '' OR d.device_name LIKE @deviceLike ESCAPE '\')
              AND (@model = '' OR d.device_model LIKE @modelLike ESCAPE '\')
              AND (@version = '' OR d.version LIKE @versionLike ESCAPE '\')
              AND (@docType = '' OR d.doc_type = @docType)
            """;
        command.Parameters.AddWithValue("@customer", customer);
        command.Parameters.AddWithValue("@device", device);
        command.Parameters.AddWithValue("@deviceLike", LikePattern(device));
        command.Parameters.AddWithValue("@model", model);
        command.Parameters.AddWithValue("@modelLike", LikePattern(model));
        command.Parameters.AddWithValue("@version", version);
        command.Parameters.AddWithValue("@versionLike", LikePattern(version));
        command.Parameters.AddWithValue("@docType", docType);

        var scored = new List<KnowledgeSearchHit>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var dims = reader.GetInt32(5);
            if (dims != queryVector.Length || reader.IsDBNull(6))
                continue;
            var blob = (byte[])reader.GetValue(6);
            if (blob.Length != dims * sizeof(float))
                continue;
            var vec = new float[dims];
            Buffer.BlockCopy(blob, 0, vec, 0, blob.Length);
            var score = CosineSimilarity(queryVector, vec);
            if (score <= 0)
                continue;

            var document = ReadDocument(reader, 7);
            scored.Add(new KnowledgeSearchHit(
                document,
                reader.GetInt64(0),
                reader.GetInt32(1),
                reader.IsDBNull(2) ? null : reader.GetInt32(2),
                reader.IsDBNull(3) ? "" : reader.GetString(3),
                reader.IsDBNull(4) ? "" : reader.GetString(4),
                "",
                score));
        }

        return scored
            .OrderByDescending(hit => hit.Score)
            .Take(limit)
            .ToList();
    }

    private static double CosineSimilarity(float[] a, float[] b)
    {
        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * (double)b[i];
            normA += a[i] * (double)a[i];
            normB += b[i] * (double)b[i];
        }
        var denom = Math.Sqrt(normA) * Math.Sqrt(normB);
        return denom <= 1e-12 ? 0 : dot / denom;
    }

    public int CountChunks(string customerId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM chunks WHERE customer_id = @customer";
        command.Parameters.AddWithValue("@customer", customerId ?? "");
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>索引表总行数（含所有客户），用于验证删除资料后索引同步清空。</summary>
    public int CountIndexEntries()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM chunks_fts";
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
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

    private static void AddFilterParameters(
        SqliteCommand command,
        string customer,
        string? device,
        string? model,
        string? version,
        KnowledgeDocType? docType)
    {
        command.Parameters.AddWithValue("@customer", customer);
        command.Parameters.AddWithValue("@device", (device ?? "").Trim());
        command.Parameters.AddWithValue("@deviceLike", LikePattern(device));
        command.Parameters.AddWithValue("@model", (model ?? "").Trim());
        command.Parameters.AddWithValue("@modelLike", LikePattern(model));
        command.Parameters.AddWithValue("@version", (version ?? "").Trim());
        command.Parameters.AddWithValue("@versionLike", LikePattern(version));
        command.Parameters.AddWithValue("@docType",
            docType.HasValue && docType.Value != KnowledgeDocType.Other ? docType.Value.ToString() : "");
    }

    private static void AddSearchParameters(
        SqliteCommand command,
        string match,
        string customer,
        string device,
        string model,
        string version,
        string docType)
    {
        command.Parameters.AddWithValue("@match", match);
        command.Parameters.AddWithValue("@customer", customer);
        command.Parameters.AddWithValue("@device", device);
        command.Parameters.AddWithValue("@deviceLike", LikePattern(device));
        command.Parameters.AddWithValue("@model", model);
        command.Parameters.AddWithValue("@modelLike", LikePattern(model));
        command.Parameters.AddWithValue("@version", version);
        command.Parameters.AddWithValue("@versionLike", LikePattern(version));
        command.Parameters.AddWithValue("@docType", docType);
    }

    private static string LikePattern(string? value)
    {
        var escaped = (value ?? "").Trim()
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
        return "%" + escaped + "%";
    }

    private static KnowledgeDocumentInfo ReadDocument(SqliteDataReader reader, int offset)
    {
        var formatText = reader.IsDBNull(offset + 4) ? "" : reader.GetString(offset + 4);
        var docTypeText = reader.IsDBNull(offset + 5) ? "" : reader.GetString(offset + 5);
        Enum.TryParse<KnowledgeFormat>(formatText, ignoreCase: true, out var format);
        Enum.TryParse<KnowledgeDocType>(docTypeText, ignoreCase: true, out var docType);
        return new KnowledgeDocumentInfo
        {
            Id = reader.GetString(offset + 0),
            CustomerId = reader.GetString(offset + 1),
            Title = reader.GetString(offset + 2),
            FileName = reader.GetString(offset + 3),
            Format = format,
            DocType = docType,
            DeviceName = reader.IsDBNull(offset + 6) ? "" : reader.GetString(offset + 6),
            DeviceModel = reader.IsDBNull(offset + 7) ? "" : reader.GetString(offset + 7),
            Version = reader.IsDBNull(offset + 8) ? "" : reader.GetString(offset + 8),
            PageCount = reader.IsDBNull(offset + 9) ? 0 : reader.GetInt32(offset + 9),
            ChunkCount = reader.IsDBNull(offset + 10) ? 0 : reader.GetInt32(offset + 10),
            SizeBytes = reader.IsDBNull(offset + 11) ? 0 : reader.GetInt64(offset + 11),
            Checksum = reader.IsDBNull(offset + 12) ? "" : reader.GetString(offset + 12),
            SourcePath = reader.IsDBNull(offset + 13) ? "" : reader.GetString(offset + 13),
            StoredPath = reader.IsDBNull(offset + 14) ? "" : reader.GetString(offset + 14),
            ImportedAt = ParseTime(reader.IsDBNull(offset + 15) ? "" : reader.GetString(offset + 15)),
            ImportedBy = reader.IsDBNull(offset + 16) ? "" : reader.GetString(offset + 16),
        };
    }

    private static DateTime ParseTime(string text)
        => DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value)
            ? value
            : default;
}
