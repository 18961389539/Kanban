using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using MainAPP.Resources;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace MainAPP.Services;

/// <summary>
/// 技术资料文本提取：PDF（按页，带页码）、DOCX（按标题样式分章节，表格转文本）、
/// XLSX（按工作表，行转文本）、TXT / Markdown（按章节标题）。全部本地解析，不访问网络。
/// </summary>
internal static class DocumentTextExtractor
{
    private static readonly Regex TxtHeading = new(
        AssistantKnowledgeVocabulary.TxtHeadingPattern,
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static KnowledgeFormat? DetectFormat(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            ".pdf" => KnowledgeFormat.Pdf,
            ".docx" => KnowledgeFormat.Docx,
            ".xlsx" => KnowledgeFormat.Xlsx,
            ".txt" => KnowledgeFormat.Txt,
            ".md" or ".markdown" => KnowledgeFormat.Md,
            _ => null,
        };
    }

    public static IReadOnlyList<KnowledgeExtractedBlock> Extract(string path, KnowledgeFormat format)
        => format switch
        {
            KnowledgeFormat.Pdf => ExtractPdf(path),
            KnowledgeFormat.Docx => ExtractDocx(path),
            KnowledgeFormat.Xlsx => ExtractXlsx(path),
            KnowledgeFormat.Txt => ExtractText(path, markdown: false),
            KnowledgeFormat.Md => ExtractText(path, markdown: true),
            _ => [],
        };

    // ──────────── PDF：每页一个块，带页码 ────────────

    private static IReadOnlyList<KnowledgeExtractedBlock> ExtractPdf(string path)
    {
        var blocks = new List<KnowledgeExtractedBlock>();
        try
        {
            using var document = PdfDocument.Open(path);
            foreach (var page in document.GetPages())
            {
                var text = Normalize(ContentOrderTextExtractor.GetText(page));
                if (text.Length == 0)
                    text = Normalize(page.Text);
                if (text.Length == 0)
                    continue;
                blocks.Add(new KnowledgeExtractedBlock(page.Number, AssistantKnowledgeVocabulary.EmptySection, text));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not KnowledgeFormatException)
        {
            throw new KnowledgeFormatException(AssistantKnowledgeVocabulary.InvalidPdf);
        }
        return blocks;
    }

    // ──────────── DOCX：读取 word/document.xml，按标题样式分章节 ────────────

    private static IReadOnlyList<KnowledgeExtractedBlock> ExtractDocx(string path)
    {
        using var archive = OpenArchive(path, AssistantKnowledgeVocabulary.InvalidDocx);
        var entry = FindEntry(archive, "word/document.xml");
        if (entry == null)
            throw new KnowledgeFormatException(AssistantKnowledgeVocabulary.InvalidDocx);

        XDocument document;
        try
        {
            using var stream = entry.Open();
            document = XDocument.Load(stream);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException)
        {
            throw new KnowledgeFormatException(AssistantKnowledgeVocabulary.InvalidDocx);
        }

        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var body = document.Root?.Element(w + "body");
        if (body == null)
            throw new KnowledgeFormatException(AssistantKnowledgeVocabulary.InvalidDocx);

        var blocks = new List<KnowledgeExtractedBlock>();
        var headingStack = new List<(int Level, string Text)>();
        var currentSection = AssistantKnowledgeVocabulary.EmptySection;
        var buffer = new StringBuilder();

        void Flush()
        {
            var text = Normalize(buffer.ToString());
            buffer.Clear();
            if (text.Length > 0)
                blocks.Add(new KnowledgeExtractedBlock(null, currentSection, text));
        }

        foreach (var element in body.Elements())
        {
            if (element.Name == w + "p")
            {
                var text = ParagraphText(element, w);
                if (text.Length == 0)
                    continue;
                var level = HeadingLevel(element, w);
                if (level > 0 && text.Length <= 80)
                {
                    Flush();
                    headingStack.RemoveAll(item => item.Level >= level);
                    headingStack.Add((level, text));
                    currentSection = string.Join(" / ", headingStack.Select(item => item.Text));
                    continue;
                }
                if (buffer.Length > 0)
                    buffer.Append('\n');
                buffer.Append(text);
            }
            else if (element.Name == w + "tbl")
            {
                foreach (var row in element.Elements(w + "tr"))
                {
                    var cells = row.Elements(w + "tc")
                        .Select(cell => string.Join(" ",
                            cell.Elements(w + "p").Select(paragraph => ParagraphText(paragraph, w)).Where(text => text.Length > 0)))
                        .Where(text => text.Length > 0)
                        .ToList();
                    if (cells.Count == 0)
                        continue;
                    if (buffer.Length > 0)
                        buffer.Append('\n');
                    buffer.Append(string.Join(" | ", cells));
                }
            }
        }
        Flush();
        return blocks;
    }

    private static string ParagraphText(XElement paragraph, XNamespace w)
    {
        var builder = new StringBuilder();
        foreach (var node in paragraph.Descendants())
        {
            if (node.Name == w + "t")
                builder.Append(node.Value);
            else if (node.Name == w + "tab")
                builder.Append(' ');
            else if (node.Name == w + "br")
                builder.Append('\n');
        }
        return NormalizeInline(builder.ToString());
    }

    private static int HeadingLevel(XElement paragraph, XNamespace w)
    {
        var properties = paragraph.Element(w + "pPr");
        if (properties == null)
            return 0;
        var outline = properties.Element(w + "outlineLvl")?.Attribute(w + "val")?.Value;
        if (int.TryParse(outline, NumberStyles.Integer, CultureInfo.InvariantCulture, out var outlineLevel)
            && outlineLevel is >= 0 and <= 5)
            return outlineLevel + 1;
        var style = properties.Element(w + "pStyle")?.Attribute(w + "val")?.Value ?? "";
        if (style.Length == 0)
            return 0;
        const string headingPrefix = "Heading";
        if (style.StartsWith(headingPrefix, StringComparison.OrdinalIgnoreCase)
            && int.TryParse(style[headingPrefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var heading)
            && heading is >= 1 and <= 6)
            return heading;
        var chinesePrefix = AssistantKnowledgeVocabulary.HeadingStylePrefix;
        if (style.StartsWith(chinesePrefix, StringComparison.Ordinal)
            && int.TryParse(style[chinesePrefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var cnHeading)
            && cnHeading is >= 1 and <= 6)
            return cnHeading;
        return 0;
    }

    // ──────────── XLSX：读取共享字符串与各工作表 ────────────

    private static IReadOnlyList<KnowledgeExtractedBlock> ExtractXlsx(string path)
    {
        using var archive = OpenArchive(path, AssistantKnowledgeVocabulary.InvalidXlsx);
        var shared = ReadSharedStrings(archive);
        var sheets = ReadSheets(archive);
        if (sheets.Count == 0)
            throw new KnowledgeFormatException(AssistantKnowledgeVocabulary.InvalidXlsx);

        var blocks = new List<KnowledgeExtractedBlock>();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        foreach (var (name, entry) in sheets)
        {
            var lines = new List<string>();
            try
            {
                using var stream = entry.Open();
                var document = XDocument.Load(stream);
                foreach (var row in document.Descendants(s + "row"))
                {
                    var cells = new List<string>();
                    foreach (var cell in row.Elements(s + "c"))
                    {
                        var text = CellText(cell, s, shared);
                        if (text.Length > 0)
                            cells.Add(text);
                    }
                    if (cells.Count > 0)
                        lines.Add(string.Join(" | ", cells));
                }
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException)
            {
                continue;
            }
            if (lines.Count == 0)
                continue;
            blocks.Add(new KnowledgeExtractedBlock(null, name, string.Join("\n", lines)));
        }
        return blocks;
    }

    private static IReadOnlyList<string> ReadSharedStrings(ZipArchive archive)
    {
        var entry = FindEntry(archive, "xl/sharedStrings.xml");
        if (entry == null)
            return [];
        try
        {
            using var stream = entry.Open();
            var document = XDocument.Load(stream);
            XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            return document.Descendants(s + "si")
                .Select(item => string.Concat(item.Descendants(s + "t").Select(text => text.Value)))
                .ToList();
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException)
        {
            return [];
        }
    }

    private static IReadOnlyList<(string Name, ZipArchiveEntry Entry)> ReadSheets(ZipArchive archive)
    {
        var result = new List<(string Name, ZipArchiveEntry Entry)>();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var relsEntry = FindEntry(archive, "xl/_rels/workbook.xml.rels");
        if (relsEntry != null)
        {
            try
            {
                using var stream = relsEntry.Open();
                var rels = XDocument.Load(stream);
                foreach (var rel in rels.Root?.Elements() ?? [])
                {
                    var id = rel.Attribute("Id")?.Value;
                    var target = rel.Attribute("Target")?.Value;
                    if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                        targets[id] = NormalizeZipPath(target);
                }
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException)
            {
            }
        }

        var workbookEntry = FindEntry(archive, "xl/workbook.xml");
        if (workbookEntry != null)
        {
            try
            {
                using var stream = workbookEntry.Open();
                var workbook = XDocument.Load(stream);
                var index = 0;
                foreach (var sheet in workbook.Descendants(s + "sheet"))
                {
                    index++;
                    var name = sheet.Attribute("name")?.Value ?? "Sheet" + index.ToString(CultureInfo.InvariantCulture);
                    var id = sheet.Attribute(r + "id")?.Value ?? "";
                    ZipArchiveEntry? entry = null;
                    if (targets.TryGetValue(id, out var target))
                        entry = FindEntry(archive, target);
                    entry ??= FindEntry(archive, "xl/worksheets/sheet" + index.ToString(CultureInfo.InvariantCulture) + ".xml");
                    if (entry != null)
                        result.Add((name, entry));
                }
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException)
            {
            }
        }

        if (result.Count == 0)
        {
            foreach (var entry in archive.Entries
                .Where(item => item.FullName.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase)
                    && item.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.FullName, StringComparer.OrdinalIgnoreCase))
                result.Add((Path.GetFileNameWithoutExtension(entry.FullName), entry));
        }
        return result;
    }

    private static string CellText(XElement cell, XNamespace s, IReadOnlyList<string> shared)
    {
        var type = cell.Attribute("t")?.Value ?? "";
        if (string.Equals(type, "s", StringComparison.OrdinalIgnoreCase))
        {
            var value = cell.Element(s + "v")?.Value;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
                && index >= 0 && index < shared.Count)
                return CleanCell(shared[index]);
            return "";
        }
        if (string.Equals(type, "inlineStr", StringComparison.OrdinalIgnoreCase))
            return CleanCell(string.Concat(cell.Descendants(s + "t").Select(text => text.Value)));
        if (string.Equals(type, "b", StringComparison.OrdinalIgnoreCase))
            return cell.Element(s + "v")?.Value == "1" ? "TRUE" : "FALSE";
        return CleanCell(cell.Element(s + "v")?.Value ?? "");
    }

    private static string NormalizeZipPath(string target)
    {
        var path = target.Replace('\\', '/');
        while (path.StartsWith("../", StringComparison.Ordinal))
            path = path[3..];
        path = path.TrimStart('/');
        if (path.StartsWith("xl/", StringComparison.OrdinalIgnoreCase))
            return path;
        return "xl/" + path;
    }

    private static ZipArchiveEntry? FindEntry(ZipArchive archive, string name)
        => archive.Entries.FirstOrDefault(entry => string.Equals(entry.FullName, name, StringComparison.OrdinalIgnoreCase))
           ?? archive.Entries.FirstOrDefault(entry => string.Equals(entry.FullName.Replace('\\', '/'), name, StringComparison.OrdinalIgnoreCase));

    // ──────────── TXT / Markdown：按标题分章节 ────────────

    private static IReadOnlyList<KnowledgeExtractedBlock> ExtractText(string path, bool markdown)
    {
        string raw;
        try
        {
            using var reader = new StreamReader(path, new UTF8Encoding(false, false), detectEncodingFromByteOrderMarks: true);
            raw = reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new KnowledgeFormatException(AssistantKnowledgeVocabulary.InvalidText);
        }

        var lines = raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var blocks = new List<KnowledgeExtractedBlock>();
        var headingStack = new List<(int Level, string Text)>();
        var currentSection = AssistantKnowledgeVocabulary.EmptySection;
        var buffer = new StringBuilder();
        var inFence = false;

        void Flush()
        {
            var text = Normalize(buffer.ToString());
            buffer.Clear();
            if (text.Length > 0)
                blocks.Add(new KnowledgeExtractedBlock(null, currentSection, text));
        }

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (markdown && trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                inFence = !inFence;
                if (buffer.Length > 0)
                    buffer.Append('\n');
                buffer.Append(trimmed);
                continue;
            }
            if (!inFence)
            {
                if (markdown && TryMarkdownHeading(trimmed, out var level, out var heading))
                {
                    Flush();
                    headingStack.RemoveAll(item => item.Level >= level);
                    headingStack.Add((level, heading));
                    currentSection = string.Join(" / ", headingStack.Select(item => item.Text));
                    continue;
                }
                if (!markdown && trimmed.Length is > 0 and <= 60 && TxtHeading.IsMatch(trimmed))
                {
                    Flush();
                    currentSection = trimmed;
                    continue;
                }
            }
            if (trimmed.Length == 0)
                continue;
            if (buffer.Length > 0)
                buffer.Append('\n');
            buffer.Append(trimmed);
        }
        Flush();
        return blocks;
    }

    private static bool TryMarkdownHeading(string line, out int level, out string heading)
    {
        level = 0;
        heading = "";
        if (!line.StartsWith('#'))
            return false;
        var hashes = 0;
        while (hashes < line.Length && line[hashes] == '#')
            hashes++;
        if (hashes is < 1 or > 6 || hashes >= line.Length || !char.IsWhiteSpace(line[hashes]))
            return false;
        var text = line[hashes..].Trim();
        if (text.Length == 0)
            return false;
        level = hashes;
        heading = text;
        return true;
    }

    private static ZipArchive OpenArchive(string path, string message)
    {
        try
        {
            return ZipFile.OpenRead(path);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new KnowledgeFormatException(message);
        }
    }

    private static string CleanCell(string? text)
        => NormalizeInline((text ?? "").Replace('\n', ' ').Replace('\r', ' '));

    private static string NormalizeInline(string text)
    {
        var builder = new StringBuilder(text.Length);
        var lastSpace = false;
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastSpace && builder.Length > 0)
                    builder.Append(' ');
                lastSpace = true;
            }
            else
            {
                builder.Append(ch);
                lastSpace = false;
            }
        }
        return builder.ToString().Trim();
    }

    private static string Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0);
        return string.Join("\n", lines);
    }
}
