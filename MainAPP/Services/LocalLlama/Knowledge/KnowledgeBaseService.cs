using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MainAPP.Resources;

namespace MainAPP.Services;

/// <summary>可选的知识库文本向量化接口；未注入时自动退回纯 SQLite FTS5 离线检索。</summary>
public interface IKnowledgeEmbedder
{
    string ModelName { get; }

    Task<float[]?> EmbedAsync(string text, CancellationToken cancellationToken = default);
}

/// <summary>
/// 设备专属知识库（RAG）服务：导入资料 → 文本解析 → 按章节/页切分 → SQLite FTS5 全文索引 → 混合过滤检索。
/// 所有操作都带客户编号；检索完全离线，结果带文件名称与页码/章节出处。
/// </summary>
public sealed class KnowledgeBaseService
{
    public const string DefaultCustomerId = "default";
    public const int MaxTitleLength = 120;
    public const int MaxQueryLength = 120;
    public const int DefaultLimit = 5;
    private const int SnippetBefore = 48;
    private const int SnippetAfter = 120;

    private readonly KnowledgeStore _store;
    private readonly IKnowledgeEmbedder? _embedder;
    private readonly string _customerId;

    public KnowledgeBaseService(KnowledgeStore store, string? customerId = null, IKnowledgeEmbedder? embedder = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _embedder = embedder;
        _customerId = NormalizeCustomer(customerId ?? Environment.GetEnvironmentVariable("KANBAN_CUSTOMER_ID"));
    }

    public KnowledgeStore Store => _store;

    /// <summary>当前部署的客户编号：构造参数优先，其次环境变量 KANBAN_CUSTOMER_ID，最后 default。</summary>
    public string CustomerId => _customerId;

    public static string NormalizeCustomer(string? customerId)
    {
        var value = (customerId ?? "").Trim();
        return value.Length == 0 ? DefaultCustomerId : value;
    }

    /// <summary>把客户编号转成安全的目录名：去掉路径分隔符和非法文件名字符，保留中文等合法字符。</summary>
    public static string SafeSegment(string? value)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0)
            return DefaultCustomerId;
        var builder = new StringBuilder(text.Length);
        var invalid = Path.GetInvalidFileNameChars();
        foreach (var ch in text)
        {
            if (ch == '/' || ch == '\\' || ch == ':' || Array.IndexOf(invalid, ch) >= 0)
                builder.Append('_');
            else
                builder.Append(ch);
        }
        var result = builder.ToString().Trim().TrimEnd('.');
        if (result.Length == 0 || result is "." or "..")
            return DefaultCustomerId;
        return result;
    }

    /// <summary>导入前校验文件路径与格式；通过时返回 true 并给出格式。</summary>
    public bool ValidateFile(string? filePath, out KnowledgeFormat format, out string problem)
    {
        format = KnowledgeFormat.Txt;
        problem = "";
        var path = CleanPath(filePath);
        if (path.Length == 0)
        {
            problem = AssistantKnowledgeVocabulary.ImportPathRequired;
            return false;
        }
        if (!File.Exists(path))
        {
            problem = AssistantKnowledgeVocabulary.ImportFileNotFound;
            return false;
        }
        var detected = DocumentTextExtractor.DetectFormat(path);
        if (detected == null)
        {
            var extension = Path.GetExtension(path);
            problem = string.Format(CultureInfo.InvariantCulture,
                AssistantKnowledgeVocabulary.ImportUnsupportedFormat,
                extension.Length > 1 ? extension : path);
            return false;
        }
        format = detected.Value;
        return true;
    }

    public KnowledgeImportResult Import(KnowledgeImportRequest request, DateTime now)
    {
        var customer = ResolveCustomer(request.CustomerId);
        if (!ValidateFile(request.FilePath, out var format, out var problem))
            return new KnowledgeImportResult(false, null, problem);
        var path = CleanPath(request.FilePath);
        var extension = Path.GetExtension(path).ToLowerInvariant();

        IReadOnlyList<KnowledgeExtractedBlock> blocks;
        try
        {
            blocks = DocumentTextExtractor.Extract(path, format);
        }
        catch (KnowledgeFormatException ex)
        {
            return new KnowledgeImportResult(false, null, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new KnowledgeImportResult(false, null, AssistantKnowledgeVocabulary.FormatImportReadFailed(ex.Message));
        }
        if (blocks.Count == 0)
            return new KnowledgeImportResult(false, null, AssistantKnowledgeVocabulary.ImportEmptyText);

        var chunks = KnowledgeChunker.Chunk(blocks);
        if (chunks.Count == 0)
            return new KnowledgeImportResult(false, null, AssistantKnowledgeVocabulary.ImportEmptyText);

        var checksum = ComputeChecksum(path);
        var existing = _store.FindByChecksum(customer, checksum);
        if (existing != null)
            return new KnowledgeImportResult(false, existing, AssistantKnowledgeVocabulary.FormatImportDuplicate(existing));

        var fileName = Path.GetFileName(path);
        var title = (request.Title ?? "").Trim();
        if (title.Length == 0)
            title = Path.GetFileNameWithoutExtension(path);
        if (title.Length > MaxTitleLength)
            title = title[..MaxTitleLength];

        var id = "KD-" + now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "-"
            + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var storedDirectory = Path.Combine(_store.DocumentsDirectory, SafeSegment(customer));
        var storedPath = Path.Combine(storedDirectory, id + extension);
        try
        {
            Directory.CreateDirectory(storedDirectory);
            File.Copy(path, storedPath, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new KnowledgeImportResult(false, null, AssistantKnowledgeVocabulary.FormatImportStoreFailed(ex.Message));
        }

        var document = new KnowledgeDocumentInfo
        {
            Id = id,
            CustomerId = customer,
            Title = title,
            FileName = fileName,
            Format = format,
            DocType = request.DocType,
            DeviceName = (request.DeviceName ?? "").Trim(),
            DeviceModel = (request.DeviceModel ?? "").Trim(),
            Version = (request.Version ?? "").Trim(),
            PageCount = CountPages(blocks, format),
            ChunkCount = chunks.Count,
            SizeBytes = new FileInfo(path).Length,
            Checksum = checksum,
            SourcePath = path,
            StoredPath = storedPath,
            ImportedAt = now,
            ImportedBy = (request.ImportedBy ?? "").Trim(),
        };

        try
        {
            _store.AddDocument(document, chunks);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            TryDeleteFile(storedPath);
            return new KnowledgeImportResult(false, null, AssistantKnowledgeVocabulary.FormatImportStoreFailed(ex.Message));
        }
        WriteIndexManifest(customer, document);
        return new KnowledgeImportResult(true, document, AssistantKnowledgeVocabulary.FormatImportSuccess(document));
    }

    /// <summary>按文档 ID 或文件名 / 标题查找当前客户的资料。</summary>
    public KnowledgeLookupResult Lookup(string? customerId, string? idOrName)
    {
        var customer = ResolveCustomer(customerId);
        var query = (idOrName ?? "").Trim();
        if (query.Length == 0)
            return new KnowledgeLookupResult(false, false, null, []);
        var documents = _store.QueryDocuments(customer);
        var byId = documents.FirstOrDefault(document => string.Equals(document.Id, query, StringComparison.OrdinalIgnoreCase));
        if (byId != null)
            return new KnowledgeLookupResult(true, false, byId, [byId]);
        var matches = documents
            .Where(document => string.Equals(document.FileName, query, StringComparison.OrdinalIgnoreCase)
                || string.Equals(document.Title, query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return matches.Count switch
        {
            0 => new KnowledgeLookupResult(false, false, null, []),
            1 => new KnowledgeLookupResult(true, false, matches[0], matches),
            _ => new KnowledgeLookupResult(false, true, null, matches),
        };
    }

    public KnowledgeDeleteResult Delete(string? customerId, string? idOrName, DateTime now)
    {
        var customer = ResolveCustomer(customerId);
        var query = (idOrName ?? "").Trim();
        if (query.Length == 0)
            return new KnowledgeDeleteResult(false, null, 0, AssistantKnowledgeVocabulary.DeleteIdRequired);
        var lookup = Lookup(customer, query);
        if (lookup.Ambiguous)
            return new KnowledgeDeleteResult(false, null, 0, AssistantKnowledgeVocabulary.FormatDeleteAmbiguous(query, lookup.Matches));
        if (!lookup.Found || lookup.Document == null)
            return new KnowledgeDeleteResult(false, null, 0, string.Format(CultureInfo.InvariantCulture, AssistantKnowledgeVocabulary.DeleteNotFound, query));

        var document = lookup.Document;
        var removed = _store.DeleteDocument(customer, document.Id);
        if (_store.GetDocument(customer, document.Id) != null)
            return new KnowledgeDeleteResult(false, document, 0, AssistantKnowledgeVocabulary.DeleteFailed);

        if (removed <= 0)
            removed = document.ChunkCount;
        TryDeleteFile(document.StoredPath);
        TryDeleteDirectory(Path.Combine(_store.AttachmentsDirectory, SafeSegment(customer), document.Id));
        RemoveIndexManifest(customer, document.Id);
        return new KnowledgeDeleteResult(true, document, removed, AssistantKnowledgeVocabulary.FormatDeleteSuccess(document, removed));
    }

    public KnowledgeSearchResult Search(KnowledgeSearchRequest request)
    {
        var customer = ResolveCustomer(request.CustomerId);
        var query = (request.Query ?? "").Trim();
        if (query.Length > MaxQueryLength)
            query = query[..MaxQueryLength];
        var device = (request.Device ?? "").Trim();
        var model = (request.Model ?? "").Trim();
        var version = (request.Version ?? "").Trim();
        var docType = request.DocType.HasValue && request.DocType.Value != KnowledgeDocType.Other ? request.DocType : null;
        if (query.Length == 0)
            return new KnowledgeSearchResult(query, customer, [], 0, false, device, model, version, docType);

        var limit = Math.Clamp(request.Limit <= 0 ? DefaultLimit : request.Limit, 1, 20);
        var normalized = request with
        {
            Query = query,
            CustomerId = customer,
            Device = device,
            Model = model,
            Version = version,
            DocType = docType,
            Limit = limit,
        };
        var hits = _store.Search(normalized, out var total);
        var enriched = hits
            .Select(hit => hit with { Snippet = BuildSnippet(hit.Content, query) })
            .ToList();
        return new KnowledgeSearchResult(query, customer, enriched, total, true, device, model, version, docType);
    }

    /// <summary>为尚未生成向量的知识分片建立向量索引（可选能力）。</summary>
    public async Task<int> IndexEmbeddingsAsync(string? documentId = null, CancellationToken cancellationToken = default)
    {
        if (_embedder is null)
            return 0;

        var pending = _store.GetChunksForEmbedding(_customerId, documentId);
        if (pending.Count == 0)
            return 0;

        var batch = new List<(long ChunkId, float[] Vector)>();
        foreach (var (chunkId, content) in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(content))
                continue;
            var vec = await _embedder.EmbedAsync(content, cancellationToken).ConfigureAwait(false);
            if (vec is { Length: > 0 })
                batch.Add((chunkId, vec));
        }

        _store.SaveChunkEmbeddings(batch, _embedder.ModelName);
        return batch.Count;
    }

    /// <summary>
    /// 混合检索：结合 FTS5 词法匹配与可选向量相似度，采用 RRF（Reciprocal Rank Fusion）融合排序。
    /// 未配置向量模型时自动退回纯 FTS5 检索。
    /// </summary>
    public async Task<KnowledgeSearchResult> SearchHybridAsync(
        KnowledgeSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        var fts = Search(request);
        if (_embedder is null || string.IsNullOrWhiteSpace(fts.Query))
            return fts;

        var queryVec = await _embedder.EmbedAsync(fts.Query, cancellationToken).ConfigureAwait(false);
        if (queryVec is not { Length: > 0 })
            return fts;

        var limit = Math.Clamp(request.Limit <= 0 ? DefaultLimit : request.Limit, 1, 20);
        var normalized = request with
        {
            Query = fts.Query,
            CustomerId = fts.CustomerId,
            Device = fts.Device,
            Model = fts.Model,
            Version = fts.Version,
            DocType = fts.DocType,
            Limit = limit,
        };
        var vectorHits = _store.SearchVector(normalized, queryVec, limit * 3);
        if (vectorHits.Count == 0)
            return fts;

        const double k = 60.0;
        var fused = new Dictionary<long, (KnowledgeSearchHit Hit, double RrfScore)>();
        for (var i = 0; i < fts.Hits.Count; i++)
        {
            var hit = fts.Hits[i];
            fused[hit.ChunkId] = (hit, 1.0 / (k + i + 1));
        }

        for (var i = 0; i < vectorHits.Count; i++)
        {
            var hit = vectorHits[i];
            var rrf = 1.0 / (k + i + 1);
            if (fused.TryGetValue(hit.ChunkId, out var existing))
                fused[hit.ChunkId] = (existing.Hit, existing.RrfScore + rrf);
            else
                fused[hit.ChunkId] = (hit with { Snippet = BuildSnippet(hit.Content, fts.Query) }, rrf);
        }

        var merged = fused.Values
            .OrderByDescending(item => item.RrfScore)
            .Take(limit)
            .Select(item => item.Hit with { Score = item.RrfScore })
            .ToList();

        return new KnowledgeSearchResult(
            fts.Query,
            fts.CustomerId,
            merged,
            Math.Max(fts.TotalMatches, merged.Count),
            true,
            fts.Device,
            fts.Model,
            fts.Version,
            fts.DocType);
    }

    public IReadOnlyList<KnowledgeDocumentInfo> List(
        string? customerId = null,
        string? device = null,
        string? model = null,
        string? version = null,
        KnowledgeDocType? docType = null)
        => _store.QueryDocuments(
            ResolveCustomer(customerId),
            (device ?? "").Trim(),
            (model ?? "").Trim(),
            (version ?? "").Trim(),
            docType);

    private string ResolveCustomer(string? customerId)
        => NormalizeCustomer(string.IsNullOrWhiteSpace(customerId) ? _customerId : customerId);

    private static string CleanPath(string? filePath)
        => (filePath ?? "").Trim().Trim('"');

    private static int CountPages(IReadOnlyList<KnowledgeExtractedBlock> blocks, KnowledgeFormat format)
    {
        if (format == KnowledgeFormat.Xlsx)
            return blocks.Count;
        if (format != KnowledgeFormat.Pdf)
            return 0;
        var max = 0;
        foreach (var block in blocks)
        {
            if (block.PageNumber.HasValue && block.PageNumber.Value > max)
                max = block.PageNumber.Value;
        }
        return max;
    }

    private static string ComputeChecksum(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string BuildSnippet(string content, string query)
    {
        var text = content.Replace("\r", " ").Replace('\n', ' ').Trim();
        while (text.Contains("  ", StringComparison.Ordinal))
            text = text.Replace("  ", " ", StringComparison.Ordinal);
        if (text.Length == 0)
            return "";
        var terms = CjkTokenizer.Terms(query);
        var index = CjkTokenizer.IndexOfTerm(text, terms);
        if (index < 0)
            return text.Length <= SnippetBefore + SnippetAfter
                ? text
                : text[..(SnippetBefore + SnippetAfter)] + "…";
        var start = Math.Max(0, index - SnippetBefore);
        var end = Math.Min(text.Length, index + SnippetAfter);
        var snippet = text[start..end];
        if (start > 0)
            snippet = "…" + snippet;
        if (end < text.Length)
            snippet += "…";
        return snippet;
    }

    private void WriteIndexManifest(string customer, KnowledgeDocumentInfo document)
    {
        try
        {
            var directory = Path.Combine(_store.IndexesDirectory, SafeSegment(customer));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, document.Id + ".json");
            var json = JsonSerializer.Serialize(new
            {
                document.Id,
                document.Title,
                document.FileName,
                document.Format,
                document.DocType,
                document.DeviceName,
                document.DeviceModel,
                document.Version,
                document.PageCount,
                document.ChunkCount,
                document.ImportedAt,
            }, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            File.WriteAllText(path, json, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void RemoveIndexManifest(string customer, string documentId)
    {
        try
        {
            var path = Path.Combine(_store.IndexesDirectory, SafeSegment(customer), documentId + ".json");
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteFile(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteDirectory(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
