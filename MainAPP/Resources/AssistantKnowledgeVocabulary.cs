using System.Globalization;
using System.Text;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>AI 设备知识库（RAG）相关文案：工具说明、资料类型、检索结果与出处格式。</summary>
public static class AssistantKnowledgeVocabulary
{
    // ── 工具说明 ──
    public const string ToolTitleSearch = "知识库检索";
    public const string ToolDescSearch = "检索本机设备知识库（已导入的 PDF、DOCX、XLSX、TXT、MD 技术资料）：按关键词查找相关片段，返回文件名称、页码或章节等出处。用户问到设备手册、PLC 报警代码、电气/气动原理图说明、维修记录、SOP、FMEA、点检表、备件清单、验收文件、工艺参数等资料内容时调用；可带设备、型号、版本缩小范围。回答必须注明资料出处（文件名称和页码或章节），资料里没有的内容不要编造。";
    public const string ToolTitleList = "知识库目录";
    public const string ToolDescList = "列出本机设备知识库已导入的资料：标题、文件名称、资料类型、适用设备、设备型号、资料版本和索引片段数；可按设备、型号、版本、资料类型筛选。只读。";
    public const string ToolTitleImport = "导入知识库资料";
    public const string ToolDescImport = "把本机的一份技术资料导入设备知识库（支持 PDF、DOCX、XLSX、TXT、MD），解析后按章节和设备切分并建立全文索引。需要提供文件路径，建议同时给出设备、型号、版本和资料类型，便于后续按设备检索。";
    public const string ToolTitleDelete = "删除知识库资料";
    public const string ToolDescDelete = "按文档 ID 或文件名称删除设备知识库里的一份资料，同时清除它的全部索引片段；需要人工确认。";

    // ── 参数说明 ──
    public const string ParamQueryDesc = "检索关键词，尽量简短具体，例如“气压低报警”“夹具超时 E-1023”。";
    public const string ParamDeviceDesc = "适用设备名，可留空；这台表示当前选中的设备。";
    public const string ParamModelDesc = "设备型号，例如 IRB 6700，可留空。";
    public const string ParamVersionDesc = "资料版本，例如 V2.1，可留空。";
    public const string ParamDocTypeDesc = "资料类型，例如 PLC 报警代码表、ABB 机器人手册、电气原理图、机械使用手册、气动原理图、维修记录、SOP、FMEA、点检表、备件清单、设备验收文件、工艺参数说明；可留空。";
    public const string ParamPathDesc = "要导入的本机文件完整路径，支持 PDF、DOCX、XLSX、TXT、MD。";
    public const string ParamTitleDesc = "资料标题，可留空，默认用文件名。";
    public const string ParamIdDesc = "文档 ID，或文件名称 / 标题。";

    // ── 资料类型名称 ──
    public const string DocTypeOther = "其他资料";
    public const string DocTypePlcAlarmTable = "PLC 报警代码表";
    public const string DocTypeRobotManual = "ABB 机器人手册";
    public const string DocTypeElectricalSchematic = "电气原理图";
    public const string DocTypeMechanicalManual = "机械使用手册";
    public const string DocTypePneumaticSchematic = "气动原理图";
    public const string DocTypeMaintenanceRecord = "维修记录";
    public const string DocTypeSop = "SOP";
    public const string DocTypeFmea = "FMEA";
    public const string DocTypeInspectionChecklist = "点检表";
    public const string DocTypeSparePartsList = "备件清单";
    public const string DocTypeAcceptanceDocument = "设备验收文件";
    public const string DocTypeProcessParameter = "工艺参数说明";

    private static readonly (KnowledgeDocType Type, string Name, string[] Aliases)[] DocTypes =
    [
        (KnowledgeDocType.PlcAlarmTable, DocTypePlcAlarmTable, ["PLC报警代码表", "PLC报警代码", "报警代码表", "报警代码", "plc报警"]),
        (KnowledgeDocType.RobotManual, DocTypeRobotManual, ["ABB机器人手册", "机器人手册", "ABB手册", "abb机器人"]),
        (KnowledgeDocType.ElectricalSchematic, DocTypeElectricalSchematic, ["电气图", "电气原理", "电路图"]),
        (KnowledgeDocType.MechanicalManual, DocTypeMechanicalManual, ["机械手册", "机械使用", "机械说明"]),
        (KnowledgeDocType.PneumaticSchematic, DocTypePneumaticSchematic, ["气动图", "气动原理", "气路图"]),
        (KnowledgeDocType.MaintenanceRecord, DocTypeMaintenanceRecord, ["维修", "维修履历", "检修记录"]),
        (KnowledgeDocType.Sop, DocTypeSop, ["作业指导书", "标准作业", "操作规程", "操作规范"]),
        (KnowledgeDocType.Fmea, DocTypeFmea, ["失效模式", "失效模式分析", "fmea分析"]),
        (KnowledgeDocType.InspectionChecklist, DocTypeInspectionChecklist, ["点检", "日常点检", "点检清单"]),
        (KnowledgeDocType.SparePartsList, DocTypeSparePartsList, ["备件", "备品备件", "备件表"]),
        (KnowledgeDocType.AcceptanceDocument, DocTypeAcceptanceDocument, ["验收文件", "验收报告", "设备验收", "验收"]),
        (KnowledgeDocType.ProcessParameter, DocTypeProcessParameter, ["工艺参数", "工艺说明", "参数说明"]),
    ];

    public static string DocTypeName(KnowledgeDocType type)
    {
        foreach (var entry in DocTypes)
        {
            if (entry.Type == type)
                return entry.Name;
        }
        return DocTypeOther;
    }

    public static string SupportedDocTypes
        => string.Join("、", DocTypes.Select(entry => entry.Name));

    public static bool TryParseDocType(string? text, out KnowledgeDocType type)
    {
        type = KnowledgeDocType.Other;
        var value = (text ?? "").Trim();
        if (value.Length == 0)
            return true;
        if (Enum.TryParse<KnowledgeDocType>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
        {
            type = parsed;
            return true;
        }
        foreach (var entry in DocTypes)
        {
            if (string.Equals(entry.Name, value, StringComparison.OrdinalIgnoreCase)
                || entry.Aliases.Any(alias => string.Equals(alias, value, StringComparison.OrdinalIgnoreCase)))
            {
                type = entry.Type;
                return true;
            }
        }
        return false;
    }

    public static string FormatName(KnowledgeFormat format) => format switch
    {
        KnowledgeFormat.Pdf => "PDF",
        KnowledgeFormat.Docx => "DOCX",
        KnowledgeFormat.Xlsx => "XLSX",
        KnowledgeFormat.Txt => "TXT",
        KnowledgeFormat.Md => "Markdown",
        _ => format.ToString(),
    };

    // ── 通用提示 ──
    public const string NotConfigured = "设备知识库没有配置。";

    // ── 导入 ──
    public const string ImportPathRequired = "需要提供要导入的文件路径。";
    public const string ImportFileNotFound = "没有找到要导入的文件，请确认路径是否正确。";
    public const string ImportUnsupportedFormat = "只支持 PDF、DOCX、XLSX、TXT、MD 文件，不支持 {0}。";
    public const string ImportEmptyText = "文件里没有可提取的文字内容（可能是扫描件或空文件），未导入。";
    public const string ImportDuplicate = "这份文件已经导入过（文档 ID：{0}，标题：{1}），未重复导入。";
    public const string ImportReadFailed = "读取资料失败：{0}";
    public const string ImportStoreFailed = "写入知识库失败：{0}";
    public const string ImportSuccess = "已导入《{0}》（{1}，{2} 个索引片段）。";
    public const string ImportSuccessWithPages = "已导入《{0}》（{1}，共 {2} 页/表，{3} 个索引片段）。";
    public const string ImportTitleTooLong = "资料标题不能超过 {0} 个字符。";
    public const string ImportTitle = "导入知识库资料";
    public const string ImportSummary = "导入《{0}》到设备知识库（类型：{1}；设备：{2}；型号：{3}；版本：{4}）。";
    public const string ImportPathMissing = "文件不存在：{0}";

    // ── 删除 ──
    public const string DeleteIdRequired = "需要提供要删除的文档 ID 或文件名称。";
    public const string DeleteNotFound = "知识库里没有找到资料 {0}。";
    public const string DeleteAmbiguous = "有多份资料匹配 {0}：{1}。请用文档 ID 指定。";
    public const string DeleteSuccess = "已删除《{0}》（{1}）及其 {2} 个索引片段。";
    public const string DeleteFailed = "删除知识库资料失败。";
    public const string DeleteTitle = "删除知识库资料";
    public const string DeleteSummary = "将删除《{0}》（文件：{1}）及其 {2} 个索引片段，删除后不可恢复。";
    public const string FieldDocumentId = "文档 ID";
    public const string FieldTitle = "资料标题";
    public const string FieldFileName = "文件名称";
    public const string FieldDocType = "资料类型";
    public const string FieldDevice = "适用设备";
    public const string FieldModel = "设备型号";
    public const string FieldVersion = "资料版本";
    public const string FieldChunks = "索引片段";
    public const string FieldNone = "无";
    public const string Dash = "-";

    // ── 检索 ──
    public const string SearchNoQuery = "需要提供检索关键词。";
    public const string SearchNoHit = "设备知识库里没有找到与「{0}」相关的资料{1}。可以先查看知识库目录，确认资料是否已导入以及设备、型号、版本筛选是否正确。";
    public const string SearchHeader = "知识库检索「{0}」：命中 {1} 段{2}。";
    public const string SearchMore = "，只显示前 {0} 段";
    public const string SearchHitLine = "{0}. 《{1}》 {2}（文件：{3}）";
    public const string SearchHitMeta = "   资料：{0}";
    public const string SearchHitContent = "   内容：{0}";
    public const string SearchFootnote = "（以上内容来自设备知识库；回答时请注明文件名称和页码或章节，资料未提及的内容不要编造。）";
    public const string MetaSeparator = "｜";
    public const string MetaDevice = "设备：{0}";
    public const string MetaModel = "型号：{0}";
    public const string MetaVersion = "版本：{0}";
    public const string MetaType = "类型：{0}";
    public const string FilterDevice = "设备={0}";
    public const string FilterModel = "型号={0}";
    public const string FilterVersion = "版本={0}";
    public const string FilterType = "类型={0}";
    public const string FilterJoiner = "，";
    public const string CitationPage = "第 {0} 页";
    public const string CitationSection = "章节：{0}";
    public const string CitationSheet = "工作表：{0}";
    public const string CitationParagraph = "第 {0} 段";
    public const string DocTypeInvalid = "不支持的资料类型「{0}」，可选：{1}。";

    // ── 目录 ──
    public const string ListEmpty = "知识库里还没有导入资料{0}。";
    public const string ListHeader = "知识库目录（客户：{0}，共 {1} 份资料）{2}：";
    public const string ListItem = "{0}. {1}｜《{2}》 文件：{3}｜类型：{4}｜设备：{5}｜型号：{6}｜版本：{7}｜{8} 个片段｜导入于 {9}";
    public const string ListFilterSuffix = "（{0}）";

    public static string FormatImportSuccess(KnowledgeDocumentInfo document)
        => document.PageCount > 0
            ? string.Format(CultureInfo.InvariantCulture, ImportSuccessWithPages, document.Title, DocTypeName(document.DocType), document.PageCount, document.ChunkCount)
            : string.Format(CultureInfo.InvariantCulture, ImportSuccess, document.Title, DocTypeName(document.DocType), document.ChunkCount);

    public static string FormatImportSummary(string title, KnowledgeDocType docType, string device, string model, string version)
        => string.Format(CultureInfo.InvariantCulture, ImportSummary, title, DocTypeName(docType), DisplayOrDash(device), DisplayOrDash(model), DisplayOrDash(version));

    public static string FormatDeleteSummary(KnowledgeDocumentInfo document)
        => string.Format(CultureInfo.InvariantCulture, DeleteSummary, document.Title, document.FileName, document.ChunkCount);

    public static string FormatDeleteSuccess(KnowledgeDocumentInfo document, int removedChunks)
        => string.Format(CultureInfo.InvariantCulture, DeleteSuccess, document.Title, document.FileName, removedChunks);

    public static string FormatDeleteAmbiguous(string query, IReadOnlyList<KnowledgeDocumentInfo> matches)
        => string.Format(CultureInfo.InvariantCulture, DeleteAmbiguous, query,
            string.Join("、", matches.Take(5).Select(document => document.Title + "（" + document.Id + "）")));

    public static string FormatDocTypeInvalid(string? value)
        => string.Format(CultureInfo.InvariantCulture, DocTypeInvalid, value ?? "", SupportedDocTypes);

    public static string FormatImportDuplicate(KnowledgeDocumentInfo existing)
        => string.Format(CultureInfo.InvariantCulture, ImportDuplicate, existing.Id, existing.Title);

    /// <summary>把「这台 / 当前设备 / 全厂」等说法解析成设备过滤条件；全厂或空表示不按设备过滤。</summary>
    public static string ResolveDeviceFilter(string? device, string? selectedDeviceName)
    {
        var value = (device ?? "").Trim();
        if (value.Length == 0)
            return "";
        if (AssistantEvidenceVocabulary.CurrentDeviceWords.Contains(value, StringComparer.OrdinalIgnoreCase))
            return (selectedDeviceName ?? "").Trim();
        if (AssistantEvidenceVocabulary.PlantWords.Contains(value, StringComparer.OrdinalIgnoreCase))
            return "";
        return value;
    }

    public static string FormatImportReadFailed(string detail)
        => string.Format(CultureInfo.InvariantCulture, ImportReadFailed, detail);

    public static string FormatImportStoreFailed(string detail)
        => string.Format(CultureInfo.InvariantCulture, ImportStoreFailed, detail);

    /// <summary>出处中的位置：优先页码，其次章节 / 工作表，最后按片段序号。</summary>
    public static string CitationLocator(KnowledgeDocumentInfo document, int? pageNumber, string? section, int chunkIndex)
    {
        if (pageNumber.HasValue)
            return string.Format(CultureInfo.InvariantCulture, CitationPage, pageNumber.Value);
        var sec = (section ?? "").Trim();
        if (sec.Length > 0)
            return string.Format(CultureInfo.InvariantCulture,
                document.Format == KnowledgeFormat.Xlsx ? CitationSheet : CitationSection, sec);
        return string.Format(CultureInfo.InvariantCulture, CitationParagraph, chunkIndex + 1);
    }

    public static string FormatSearchResult(KnowledgeSearchResult result, int maxHits = 4)
    {
        if (!result.HasQuery)
            return SearchNoQuery;
        var filter = FormatFilters(result.Device, result.Model, result.Version, result.DocType);
        if (result.IsEmpty)
        {
            var suffix = filter.Length == 0 ? "" : string.Format(CultureInfo.InvariantCulture, ListFilterSuffix, filter);
            return string.Format(CultureInfo.InvariantCulture, SearchNoHit, result.Query, suffix);
        }

        var builder = new StringBuilder();
        var more = result.TotalMatches > maxHits
            ? string.Format(CultureInfo.InvariantCulture, SearchMore, maxHits)
            : "";
        builder.Append(string.Format(CultureInfo.InvariantCulture, SearchHeader, result.Query, result.TotalMatches, more));
        var index = 1;
        foreach (var hit in result.Hits.Take(maxHits))
        {
            var locator = CitationLocator(hit.Document, hit.PageNumber, hit.Section, hit.ChunkIndex);
            builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture,
                SearchHitLine, index, hit.Document.Title, locator, hit.Document.FileName));
            var meta = FormatMeta(hit.Document);
            if (meta.Length > 0)
                builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, SearchHitMeta, meta));
            var snippet = hit.Snippet.Length > 0 ? hit.Snippet : hit.Content;
            builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, SearchHitContent, snippet));
            index++;
        }
        builder.Append('\n').Append(SearchFootnote);
        return builder.ToString();
    }

    public static string FormatDocumentList(
        IReadOnlyList<KnowledgeDocumentInfo> documents,
        string customerId,
        string device,
        string model,
        string version,
        KnowledgeDocType? docType)
    {
        var filter = FormatFilters(device, model, version, docType);
        var suffix = filter.Length == 0 ? "" : string.Format(CultureInfo.InvariantCulture, ListFilterSuffix, filter);
        if (documents.Count == 0)
            return string.Format(CultureInfo.InvariantCulture, ListEmpty, suffix);

        var builder = new StringBuilder();
        builder.Append(string.Format(CultureInfo.InvariantCulture, ListHeader, customerId, documents.Count, suffix));
        var index = 1;
        foreach (var document in documents)
        {
            builder.Append('\n').Append(string.Format(CultureInfo.InvariantCulture, ListItem,
                index++,
                document.Id,
                document.Title,
                document.FileName,
                DocTypeName(document.DocType),
                DisplayOrDash(document.DeviceName),
                DisplayOrDash(document.DeviceModel),
                DisplayOrDash(document.Version),
                document.ChunkCount,
                document.ImportedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
        }
        return builder.ToString();
    }

    private static string FormatFilters(string? device, string? model, string? version, KnowledgeDocType? docType)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(device))
            parts.Add(string.Format(CultureInfo.InvariantCulture, FilterDevice, device.Trim()));
        if (!string.IsNullOrWhiteSpace(model))
            parts.Add(string.Format(CultureInfo.InvariantCulture, FilterModel, model.Trim()));
        if (!string.IsNullOrWhiteSpace(version))
            parts.Add(string.Format(CultureInfo.InvariantCulture, FilterVersion, version.Trim()));
        if (docType.HasValue && docType.Value != KnowledgeDocType.Other)
            parts.Add(string.Format(CultureInfo.InvariantCulture, FilterType, DocTypeName(docType.Value)));
        return string.Join(FilterJoiner, parts);
    }

    private static string FormatMeta(KnowledgeDocumentInfo document)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(document.DeviceName))
            parts.Add(string.Format(CultureInfo.InvariantCulture, MetaDevice, document.DeviceName));
        if (!string.IsNullOrWhiteSpace(document.DeviceModel))
            parts.Add(string.Format(CultureInfo.InvariantCulture, MetaModel, document.DeviceModel));
        if (!string.IsNullOrWhiteSpace(document.Version))
            parts.Add(string.Format(CultureInfo.InvariantCulture, MetaVersion, document.Version));
        if (document.DocType != KnowledgeDocType.Other)
            parts.Add(string.Format(CultureInfo.InvariantCulture, MetaType, DocTypeName(document.DocType)));
        return string.Join(MetaSeparator, parts);
    }

    private static string DisplayOrDash(string? value)
        => string.IsNullOrWhiteSpace(value) ? Dash : value.Trim();

    // ── 解析辅助（非界面文案）──
    public const string HeadingStylePrefix = "标题";
    public const string TxtHeadingPattern = @"^第[一二三四五六七八九十百零〇0-9]+[章节篇部分]|^\d+(\.\d+){1,3}[\s、.]+\S|^[一二三四五六七八九十]+、";
    public const string EmptySection = "";

    // ── 解析失败的说明 ──
    public const string InvalidPdf = "PDF 文件无法解析或已损坏。";
    public const string InvalidDocx = "DOCX 文件缺少正文内容或已损坏。";
    public const string InvalidXlsx = "XLSX 文件缺少工作表内容或已损坏。";
    public const string InvalidText = "文本文件编码无法识别或内容为空。";
}
