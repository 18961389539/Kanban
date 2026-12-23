namespace MainAPP.Services;

/// <summary>设备知识库支持的资料文件格式。</summary>
public enum KnowledgeFormat
{
    Pdf = 0,
    Docx = 1,
    Xlsx = 2,
    Txt = 3,
    Md = 4,
}

/// <summary>设备技术资料类型：现场常见的 12 类设备资料，其他资料归入 Other。</summary>
public enum KnowledgeDocType
{
    Other = 0,
    PlcAlarmTable = 1,
    RobotManual = 2,
    ElectricalSchematic = 3,
    MechanicalManual = 4,
    PneumaticSchematic = 5,
    MaintenanceRecord = 6,
    Sop = 7,
    Fmea = 8,
    InspectionChecklist = 9,
    SparePartsList = 10,
    AcceptanceDocument = 11,
    ProcessParameter = 12,
}

/// <summary>知识库文档元数据。所有文档都属于唯一客户，查询与删除都必须带客户编号。</summary>
public sealed record KnowledgeDocumentInfo
{
    public string Id { get; init; } = "";
    public string CustomerId { get; init; } = "";
    public string Title { get; init; } = "";
    public string FileName { get; init; } = "";
    public KnowledgeFormat Format { get; init; }
    public KnowledgeDocType DocType { get; init; }
    public string DeviceName { get; init; } = "";
    public string DeviceModel { get; init; } = "";
    public string Version { get; init; } = "";
    public int PageCount { get; init; }
    public int ChunkCount { get; init; }
    public long SizeBytes { get; init; }
    public string Checksum { get; init; } = "";
    public string SourcePath { get; init; } = "";
    public string StoredPath { get; init; } = "";
    public DateTime ImportedAt { get; init; }
    public string ImportedBy { get; init; } = "";
}

/// <summary>切分后的索引片段草稿（尚未入库）。</summary>
public sealed record KnowledgeChunkDraft(int ChunkIndex, int? PageNumber, string Section, string Content);

/// <summary>文档解析出的一个内容块：PDF 按页、XLSX 按工作表、DOCX/MD/TXT 按章节。</summary>
public sealed record KnowledgeExtractedBlock(int? PageNumber, string Section, string Text);

/// <summary>知识库检索请求：客户编号 + 关键词 + 设备 / 型号 / 版本 / 资料类型过滤。</summary>
public sealed record KnowledgeSearchRequest(
    string Query,
    string CustomerId = "",
    string Device = "",
    string Model = "",
    string Version = "",
    KnowledgeDocType? DocType = null,
    int Limit = 5);

/// <summary>一条检索命中：文档元数据 + 片段位置 + 摘录 + 相关度分数。</summary>
public sealed record KnowledgeSearchHit(
    KnowledgeDocumentInfo Document,
    long ChunkId,
    int ChunkIndex,
    int? PageNumber,
    string Section,
    string Content,
    string Snippet,
    double Score);

/// <summary>检索结果（已按客户隔离）。</summary>
public sealed record KnowledgeSearchResult(
    string Query,
    string CustomerId,
    IReadOnlyList<KnowledgeSearchHit> Hits,
    int TotalMatches,
    bool HasQuery,
    string Device = "",
    string Model = "",
    string Version = "",
    KnowledgeDocType? DocType = null)
{
    public bool IsEmpty => Hits.Count == 0;
}

/// <summary>导入请求。</summary>
public sealed record KnowledgeImportRequest(
    string FilePath,
    string CustomerId = "",
    string? Title = null,
    KnowledgeDocType DocType = KnowledgeDocType.Other,
    string DeviceName = "",
    string DeviceModel = "",
    string Version = "",
    string ImportedBy = "");

public sealed record KnowledgeImportResult(bool Success, KnowledgeDocumentInfo? Document, string Message);

public sealed record KnowledgeDeleteResult(bool Success, KnowledgeDocumentInfo? Document, int RemovedChunks, string Message);

/// <summary>按文档 ID 或文件名 / 标题查找资料的结果。</summary>
public sealed record KnowledgeLookupResult(bool Found, bool Ambiguous, KnowledgeDocumentInfo? Document, IReadOnlyList<KnowledgeDocumentInfo> Matches);

/// <summary>资料格式无法解析时抛出，消息来自资源文案。</summary>
public sealed class KnowledgeFormatException(string message) : Exception(message);
