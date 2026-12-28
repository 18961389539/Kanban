using System.Globalization;
using System.Text;
using MainAPP.Services;

namespace MainAPP.Resources;

/// <summary>AI 设备知识库（RAG）相关文案：工具说明、资料类型、检索结果与出处格式。文案统一维护在 Localization.csv（AssistantKnow_*）。</summary>
public static class AssistantKnowledgeVocabulary
{
    // ── 工具说明 ──
    public static string ToolTitleSearch => Strings.AssistantKnow_ToolTitleSearch;
    public static string ToolDescSearch => Strings.AssistantKnow_ToolDescSearch;
    public static string ToolTitleList => Strings.AssistantKnow_ToolTitleList;
    public static string ToolDescList => Strings.AssistantKnow_ToolDescList;
    public static string ToolTitleImport => Strings.AssistantKnow_ToolTitleImport;
    public static string ToolDescImport => Strings.AssistantKnow_ToolDescImport;
    public static string ToolTitleDelete => Strings.AssistantKnow_ToolTitleDelete;
    public static string ToolDescDelete => Strings.AssistantKnow_ToolDescDelete;

    // ── 参数说明 ──
    public static string ParamQueryDesc => Strings.AssistantKnow_ParamQueryDesc;
    public static string ParamDeviceDesc => Strings.AssistantKnow_ParamDeviceDesc;
    public static string ParamModelDesc => Strings.AssistantKnow_ParamModelDesc;
    public static string ParamVersionDesc => Strings.AssistantKnow_ParamVersionDesc;
    public static string ParamDocTypeDesc => Strings.AssistantKnow_ParamDocTypeDesc;
    public static string ParamPathDesc => Strings.AssistantKnow_ParamPathDesc;
    public static string ParamTitleDesc => Strings.AssistantKnow_ParamTitleDesc;
    public static string ParamIdDesc => Strings.AssistantKnow_ParamIdDesc;

    // ── 资料类型名称 ──
    public static string DocTypeOther => Strings.AssistantKnow_DocTypeOther;
    public static string DocTypePlcAlarmTable => Strings.AssistantKnow_DocTypePlcAlarmTable;
    public static string DocTypeRobotManual => Strings.AssistantKnow_DocTypeRobotManual;
    public static string DocTypeElectricalSchematic => Strings.AssistantKnow_DocTypeElectricalSchematic;
    public static string DocTypeMechanicalManual => Strings.AssistantKnow_DocTypeMechanicalManual;
    public static string DocTypePneumaticSchematic => Strings.AssistantKnow_DocTypePneumaticSchematic;
    public static string DocTypeMaintenanceRecord => Strings.AssistantKnow_DocTypeMaintenanceRecord;
    public const string DocTypeSop = "SOP";
    public const string DocTypeFmea = "FMEA";
    public static string DocTypeInspectionChecklist => Strings.AssistantKnow_DocTypeInspectionChecklist;
    public static string DocTypeSparePartsList => Strings.AssistantKnow_DocTypeSparePartsList;
    public static string DocTypeAcceptanceDocument => Strings.AssistantKnow_DocTypeAcceptanceDocument;
    public static string DocTypeProcessParameter => Strings.AssistantKnow_DocTypeProcessParameter;

    private static (KnowledgeDocType Type, string Name, string[] Aliases)[] DocTypes =>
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
        => string.Join(Strings.AssistantKnow_DocListSep, DocTypes.Select(entry => entry.Name));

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
    public static string NotConfigured => Strings.AssistantKnow_NotConfigured;

    // ── 导入 ──
    public static string ImportPathRequired => Strings.AssistantKnow_ImportPathRequired;
    public static string ImportFileNotFound => Strings.AssistantKnow_ImportFileNotFound;
    public static string ImportUnsupportedFormat => Strings.AssistantKnow_ImportUnsupportedFormat;
    public static string ImportEmptyText => Strings.AssistantKnow_ImportEmptyText;
    public static string ImportDuplicate => Strings.AssistantKnow_ImportDuplicate;
    public static string ImportReadFailed => Strings.AssistantKnow_ImportReadFailed;
    public static string ImportStoreFailed => Strings.AssistantKnow_ImportStoreFailed;
    public static string ImportSuccess => Strings.AssistantKnow_ImportSuccess;
    public static string ImportSuccessWithPages => Strings.AssistantKnow_ImportSuccessWithPages;
    public static string ImportTitleTooLong => Strings.AssistantKnow_ImportTitleTooLong;
    public static string ImportTitle => Strings.AssistantKnow_ImportTitle;
    public static string ImportSummary => Strings.AssistantKnow_ImportSummary;
    public static string ImportPathMissing => Strings.AssistantKnow_ImportPathMissing;

    // ── 删除 ──
    public static string DeleteIdRequired => Strings.AssistantKnow_DeleteIdRequired;
    public static string DeleteNotFound => Strings.AssistantKnow_DeleteNotFound;
    public static string DeleteAmbiguous => Strings.AssistantKnow_DeleteAmbiguous;
    public static string DeleteSuccess => Strings.AssistantKnow_DeleteSuccess;
    public static string DeleteFailed => Strings.AssistantKnow_DeleteFailed;
    public static string DeleteTitle => Strings.AssistantKnow_DeleteTitle;
    public static string DeleteSummary => Strings.AssistantKnow_DeleteSummary;
    public static string FieldDocumentId => Strings.AssistantKnow_FieldDocumentId;
    public static string FieldTitle => Strings.AssistantKnow_FieldTitle;
    public static string FieldFileName => Strings.AssistantKnow_FieldFileName;
    public static string FieldDocType => Strings.AssistantKnow_FieldDocType;
    public static string FieldDevice => Strings.AssistantKnow_FieldDevice;
    public static string FieldModel => Strings.AssistantKnow_FieldModel;
    public static string FieldVersion => Strings.AssistantKnow_FieldVersion;
    public static string FieldChunks => Strings.AssistantKnow_FieldChunks;
    public static string FieldNone => Strings.AssistantKnow_FieldNone;
    public const string Dash = "-";

    // ── 检索 ──
    public static string SearchNoQuery => Strings.AssistantKnow_SearchNoQuery;
    public static string SearchNoHit => Strings.AssistantKnow_SearchNoHit;
    public static string SearchHeader => Strings.AssistantKnow_SearchHeader;
    public static string SearchMore => Strings.AssistantKnow_SearchMore;
    public static string SearchHitLine => Strings.AssistantKnow_SearchHitLine;
    public static string SearchHitMeta => Strings.AssistantKnow_SearchHitMeta;
    public static string SearchHitContent => Strings.AssistantKnow_SearchHitContent;
    public static string SearchFootnote => Strings.AssistantKnow_SearchFootnote;
    public const string MetaSeparator = "｜";
    public static string MetaDevice => Strings.AssistantKnow_MetaDevice;
    public static string MetaModel => Strings.AssistantKnow_MetaModel;
    public static string MetaVersion => Strings.AssistantKnow_MetaVersion;
    public static string MetaType => Strings.AssistantKnow_MetaType;
    public static string FilterDevice => Strings.AssistantKnow_FilterDevice;
    public static string FilterModel => Strings.AssistantKnow_FilterModel;
    public static string FilterVersion => Strings.AssistantKnow_FilterVersion;
    public static string FilterType => Strings.AssistantKnow_FilterType;
    public static string FilterJoiner => Strings.AssistantKnow_FilterJoiner;
    public static string CitationPage => Strings.AssistantKnow_CitationPage;
    public static string CitationSection => Strings.AssistantKnow_CitationSection;
    public static string CitationSheet => Strings.AssistantKnow_CitationSheet;
    public static string CitationParagraph => Strings.AssistantKnow_CitationParagraph;
    public static string DocTypeInvalid => Strings.AssistantKnow_DocTypeInvalid;

    // ── 目录 ──
    public static string ListEmpty => Strings.AssistantKnow_ListEmpty;
    public static string ListHeader => Strings.AssistantKnow_ListHeader;
    public static string ListItem => Strings.AssistantKnow_ListItem;
    public static string ListFilterSuffix => Strings.AssistantKnow_ListFilterSuffix;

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
