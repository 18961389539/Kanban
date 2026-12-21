using System.Text;

namespace MainAPP.Services;

/// <summary>表格列的对齐方式，来自分隔行里的冒号。</summary>
public enum MarkdownAlign
{
    Left,
    Center,
    Right,
}

/// <summary>一段样式一致的文字。Bold/Italic/Strike/Code 可叠加；Code 表示行内代码。</summary>
public sealed record MarkdownSpan(
    string Text,
    bool Bold = false,
    bool Italic = false,
    bool Strike = false,
    bool Code = false);

public abstract record MarkdownBlock;

/// <summary># 标题，Level 为 1–6。</summary>
public sealed record MarkdownHeading(int Level, IReadOnlyList<MarkdownSpan> Spans) : MarkdownBlock;

/// <summary>普通段落，Spans 里保留源文本的换行（\n）。</summary>
public sealed record MarkdownParagraph(IReadOnlyList<MarkdownSpan> Spans) : MarkdownBlock;

/// <summary>围栏代码块，Code 保留原始缩进与换行。</summary>
public sealed record MarkdownCodeBlock(string Language, string Code) : MarkdownBlock;

/// <summary>列表项。Level 为缩进层级（0 起），Marker 是列表符号（• 或 1. / 1)）。</summary>
public sealed record MarkdownListItem(int Level, string Marker, IReadOnlyList<MarkdownSpan> Spans) : MarkdownBlock;

/// <summary>引用块，多行引用合并为一个块，行间以 \n 分隔。</summary>
public sealed record MarkdownQuote(IReadOnlyList<MarkdownSpan> Spans) : MarkdownBlock;

/// <summary>表格单元格。</summary>
public sealed record MarkdownTableCell(IReadOnlyList<MarkdownSpan> Spans);

/// <summary>表格。Aligns 每列一项，Rows[0] 是表头。</summary>
public sealed record MarkdownTable(
    IReadOnlyList<MarkdownAlign> Aligns,
    IReadOnlyList<IReadOnlyList<MarkdownTableCell>> Rows) : MarkdownBlock;

/// <summary>分割线。</summary>
public sealed record MarkdownRule : MarkdownBlock;

/// <summary>
/// 助手回答用的轻量 Markdown 解析器：标题、粗/斜/删除线、行内代码、围栏代码块、
/// 有序/无序列表、引用、表格、分割线。不解析 HTML；链接只保留可读文字。
/// 未闭合的强调标记与行内代码按原样显示，未闭合的代码围栏整段降级为普通文本，
/// 这样流式输出到一半时也不会出现跳变。
/// </summary>
public static class AssistantMarkdown
{
    private const string Escapable = "\\`*_{}[]()#+-.!|~>";

    private static readonly char[] InfoSeparators = [' ', '\t'];

    public static IReadOnlyList<MarkdownBlock> Parse(string? markdown)
    {
        var blocks = new List<MarkdownBlock>();
        if (string.IsNullOrWhiteSpace(markdown))
            return blocks;

        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                i++;
                continue;
            }

            if (TryReadFence(line, out var fenceChar, out var fenceLen, out var language))
            {
                var close = FindFenceClose(lines, i + 1, fenceChar, fenceLen);
                if (close < 0)
                {
                    // 未闭合：流式输出中途整段按普通文本显示，等收尾围栏到达再切成代码块
                    blocks.Add(new MarkdownParagraph([new MarkdownSpan(string.Join("\n", lines[i..]))]));
                    break;
                }

                var code = string.Join("\n", lines[(i + 1)..close]);
                blocks.Add(new MarkdownCodeBlock(language, code));
                i = close + 1;
                continue;
            }

            if (TryReadHeading(line, out var level, out var headingText))
            {
                if (headingText.Length > 0)
                    blocks.Add(new MarkdownHeading(level, ParseInline(headingText)));
                i++;
                continue;
            }

            if (IsRule(line))
            {
                blocks.Add(new MarkdownRule());
                i++;
                continue;
            }

            if (IsTableStart(lines, i))
            {
                i = ReadTable(lines, i, blocks);
                continue;
            }

            if (TryReadQuoteLine(line, out _))
            {
                var quote = new List<string>();
                while (i < lines.Length && TryReadQuoteLine(lines[i], out var content))
                {
                    quote.Add(content);
                    i++;
                }

                var spans = ParseInline(string.Join("\n", quote).Trim('\n'));
                if (spans.Count > 0)
                    blocks.Add(new MarkdownQuote(spans));
                continue;
            }

            if (TryReadListItem(line, out var itemLevel, out var marker, out var itemText))
            {
                var parts = new List<string> { itemText };
                i++;
                while (i < lines.Length)
                {
                    var next = lines[i];
                    if (string.IsNullOrWhiteSpace(next))
                        break;
                    if (IsBlockStart(next))
                        break;
                    parts.Add(next.Trim());
                    i++;
                }

                blocks.Add(new MarkdownListItem(itemLevel, marker, ParseInline(string.Join("\n", parts))));
                continue;
            }

            var paragraph = new List<string>();
            while (i < lines.Length)
            {
                var current = lines[i];
                if (string.IsNullOrWhiteSpace(current))
                    break;
                if (paragraph.Count > 0 && (IsBlockStart(current) || IsTableStart(lines, i)))
                    break;
                paragraph.Add(current.Trim());
                i++;
            }

            var text = string.Join("\n", paragraph);
            if (text.Length > 0)
                blocks.Add(new MarkdownParagraph(ParseInline(text)));
        }

        return blocks;
    }

    // ──────────── 块级解析 ────────────

    private static bool IsBlockStart(string line)
        => TryReadFence(line, out _, out _, out _)
            || TryReadHeading(line, out _, out _)
            || IsRule(line)
            || TryReadQuoteLine(line, out _)
            || TryReadListItem(line, out _, out _, out _);

    private static bool TryReadFence(string line, out char fenceChar, out int fenceLen, out string language)
    {
        fenceChar = '\0';
        fenceLen = 0;
        language = "";
        var p = SkipSpaces(line, 0, 3);
        if (p >= line.Length || (line[p] != '`' && line[p] != '~'))
            return false;

        var ch = line[p];
        var start = p;
        while (p < line.Length && line[p] == ch)
            p++;
        var len = p - start;
        if (len < 3)
            return false;

        var rest = line[p..].Trim();
        // 反引号围栏的信息串里不能再有反引号，避免把行内 ```code``` 误判成围栏
        if (ch == '`' && rest.Contains('`'))
            return false;

        fenceChar = ch;
        fenceLen = len;
        language = rest.Length == 0 ? "" : rest.Split(InfoSeparators, 2)[0];
        return true;
    }

    private static int FindFenceClose(string[] lines, int from, char fenceChar, int fenceLen)
    {
        for (var i = from; i < lines.Length; i++)
        {
            var line = lines[i];
            var p = SkipSpaces(line, 0, 3);
            var start = p;
            while (p < line.Length && line[p] == fenceChar)
                p++;
            if (p - start >= fenceLen && line[p..].Trim().Length == 0)
                return i;
        }

        return -1;
    }

    private static bool TryReadHeading(string line, out int level, out string content)
    {
        level = 0;
        content = "";
        var p = SkipSpaces(line, 0, 3);
        var start = p;
        while (p < line.Length && line[p] == '#')
            p++;
        var count = p - start;
        if (count is < 1 or > 6)
            return false;
        if (p < line.Length && line[p] != ' ' && line[p] != '\t')
            return false;

        var rest = line[p..].Trim();
        // 去掉行尾被空格隔开的 # 序列（如 "## 标题 ##"）
        var end = rest.Length;
        while (end > 0 && rest[end - 1] == '#')
            end--;
        if (end < rest.Length && (end == 0 || rest[end - 1] == ' ' || rest[end - 1] == '\t'))
            rest = rest[..end].TrimEnd();

        level = count;
        content = rest;
        return true;
    }

    private static bool IsRule(string line)
    {
        var p = SkipSpaces(line, 0, 3);
        if (p >= line.Length)
            return false;
        var ch = line[p];
        if (ch != '-' && ch != '*' && ch != '_')
            return false;

        var count = 0;
        for (var i = p; i < line.Length; i++)
        {
            if (line[i] == ch)
                count++;
            else if (line[i] != ' ' && line[i] != '\t')
                return false;
        }

        return count >= 3;
    }

    private static bool IsTableStart(string[] lines, int index)
        => index + 1 < lines.Length
            && lines[index].Contains('|')
            && TryReadAligns(lines[index + 1], out _)
            && SplitCells(lines[index]).Count > 0;

    private static bool TryReadAligns(string line, out List<MarkdownAlign> aligns)
    {
        aligns = [];
        if (!line.Contains('-'))
            return false;
        foreach (var raw in SplitCells(line))
        {
            var cell = raw.Trim();
            if (cell.Length == 0)
                return false;
            var left = cell[0] == ':';
            var right = cell[^1] == ':';
            var body = cell.Trim(':');
            if (body.Length == 0 || body.Any(ch => ch != '-'))
                return false;
            aligns.Add(left && right
                ? MarkdownAlign.Center
                : right
                    ? MarkdownAlign.Right
                    : MarkdownAlign.Left);
        }

        return aligns.Count > 0;
    }

    private static int ReadTable(string[] lines, int start, List<MarkdownBlock> blocks)
    {
        TryReadAligns(lines[start + 1], out var aligns);
        var header = SplitCells(lines[start]);
        var columns = header.Count;
        while (aligns.Count < columns)
            aligns.Add(MarkdownAlign.Left);
        if (aligns.Count > columns)
            aligns = aligns.GetRange(0, columns);

        var rows = new List<IReadOnlyList<MarkdownTableCell>> { ToCells(header, columns) };
        var i = start + 2;
        while (i < lines.Length)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line) || !line.Contains('|') || IsBlockStart(line))
                break;
            rows.Add(ToCells(SplitCells(line), columns));
            i++;
        }

        blocks.Add(new MarkdownTable(aligns, rows));
        return i;
    }

    private static IReadOnlyList<MarkdownTableCell> ToCells(IReadOnlyList<string> cells, int columns)
    {
        var row = new List<MarkdownTableCell>(columns);
        for (var c = 0; c < columns; c++)
        {
            var text = c < cells.Count ? cells[c].Trim() : "";
            row.Add(new MarkdownTableCell(ParseInline(text)));
        }

        return row;
    }

    /// <summary>按未转义、不在行内代码里的 | 切分表格行，并去掉首尾管道产生的空单元。</summary>
    private static List<string> SplitCells(string line)
    {
        var text = line.Trim();
        var cells = new List<string>();
        var current = new StringBuilder();
        var inCode = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '\\' && i + 1 < text.Length && text[i + 1] == '|')
            {
                current.Append("\\|");
                i++;
                continue;
            }

            if (ch == '`')
                inCode = !inCode;

            if (ch == '|' && !inCode)
            {
                cells.Add(current.ToString());
                current.Clear();
                continue;
            }

            current.Append(ch);
        }

        cells.Add(current.ToString());
        if (text.StartsWith('|') && cells.Count > 0 && cells[0].Trim().Length == 0)
            cells.RemoveAt(0);
        if (text.EndsWith('|') && cells.Count > 0 && cells[^1].Trim().Length == 0)
            cells.RemoveAt(cells.Count - 1);
        return cells;
    }

    private static bool TryReadQuoteLine(string line, out string content)
    {
        content = "";
        var p = SkipSpaces(line, 0, 3);
        if (p >= line.Length || line[p] != '>')
            return false;

        while (p < line.Length && line[p] == '>')
        {
            p++;
            if (p < line.Length && (line[p] == ' ' || line[p] == '\t'))
                p++;
        }

        content = line[p..].TrimEnd();
        return true;
    }

    private static bool TryReadListItem(string line, out int level, out string marker, out string content)
    {
        level = 0;
        marker = "";
        content = "";
        var spaces = 0;
        var p = 0;
        while (p < line.Length && (line[p] == ' ' || line[p] == '\t'))
        {
            spaces += line[p] == '\t' ? 4 : 1;
            p++;
        }

        if (p >= line.Length)
            return false;

        var ch = line[p];
        if (ch is '-' or '*' or '+' or '•')
        {
            var after = p + 1;
            if (after < line.Length && line[after] != ' ' && line[after] != '\t')
                return false;
            level = Math.Min(spaces / 2, 5);
            marker = "•";
            content = after < line.Length ? line[after..].Trim() : "";
            return true;
        }

        if (!char.IsDigit(ch))
            return false;

        var q = p;
        while (q < line.Length && char.IsDigit(line[q]) && q - p < 9)
            q++;
        if (q >= line.Length || (line[q] != '.' && line[q] != ')'))
            return false;
        var afterMarker = q + 1;
        if (afterMarker < line.Length && line[afterMarker] != ' ' && line[afterMarker] != '\t')
            return false;

        level = Math.Min(spaces / 2, 5);
        marker = line[p..(q + 1)];
        content = afterMarker < line.Length ? line[afterMarker..].Trim() : "";
        return true;
    }

    private static int SkipSpaces(string line, int index, int max)
    {
        var count = 0;
        var p = index;
        while (count < max && p < line.Length && line[p] == ' ')
        {
            p++;
            count++;
        }

        return p;
    }

    // ──────────── 行内解析 ────────────

    public static IReadOnlyList<MarkdownSpan> ParseInline(string? text)
    {
        var spans = new List<MarkdownSpan>();
        if (string.IsNullOrEmpty(text))
            return spans;
        ParseInlineRange(text, 0, text.Length, false, false, false, spans);
        return spans;
    }

    private static void ParseInlineRange(
        string text,
        int start,
        int end,
        bool bold,
        bool italic,
        bool strike,
        List<MarkdownSpan> spans)
    {
        var plain = new StringBuilder();
        void Flush()
        {
            if (plain.Length == 0)
                return;
            AppendSpan(spans, new MarkdownSpan(plain.ToString(), bold, italic, strike));
            plain.Clear();
        }

        var i = start;
        while (i < end)
        {
            var ch = text[i];

            if (ch == '\\' && i + 1 < end && Escapable.Contains(text[i + 1]))
            {
                plain.Append(text[i + 1]);
                i += 2;
                continue;
            }

            if (ch == '`')
            {
                var ticks = CountRun(text, i, end, '`');
                var close = FindCodeClose(text, i + ticks, end, ticks);
                if (close >= 0)
                {
                    Flush();
                    var code = text[(i + ticks)..close];
                    if (code.Length > 1 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0)
                        code = code[1..^1];
                    AppendSpan(spans, new MarkdownSpan(code, bold, italic, strike, Code: true));
                    i = close + ticks;
                    continue;
                }

                plain.Append('`', ticks);
                i += ticks;
                continue;
            }

            if (ch == '~' && i + 1 < end && text[i + 1] == '~')
            {
                var close = FindClosing(text, i + 2, end, "~~", underscore: false);
                if (close > i + 2)
                {
                    Flush();
                    ParseInlineRange(text, i + 2, close, bold, italic, true, spans);
                    i = close + 2;
                    continue;
                }
            }

            if (ch == '!' && i + 1 < end && text[i + 1] == '[' && TryReadLink(text, i + 1, end, out var alt, out var imageEnd))
            {
                Flush();
                AppendSpan(spans, new MarkdownSpan(alt, bold, italic, strike));
                i = imageEnd;
                continue;
            }

            if (ch == '[' && TryReadLink(text, i, end, out var label, out var linkEnd))
            {
                Flush();
                // 只呈现链接文字，不渲染可点击地址（远程模型输出不可信）
                ParseInlineRange(label, 0, label.Length, bold, italic, strike, spans);
                i = linkEnd;
                continue;
            }

            if (ch is '*' or '_')
            {
                var run = CountRun(text, i, end, ch);
                var underscore = ch == '_';
                var handled = false;

                if (run >= 3 && CanOpenEmphasis(text, i, end, underscore))
                {
                    var marker = new string(ch, 3);
                    var close = FindClosing(text, i + 3, end, marker, underscore);
                    if (close > i + 3)
                    {
                        Flush();
                        ParseInlineRange(text, i + 3, close, true, true, strike, spans);
                        i = close + 3;
                        handled = true;
                    }
                }

                if (!handled && run >= 2 && CanOpenEmphasis(text, i, end, underscore))
                {
                    var marker = new string(ch, 2);
                    var close = FindClosing(text, i + 2, end, marker, underscore);
                    if (close > i + 2)
                    {
                        Flush();
                        ParseInlineRange(text, i + 2, close, true, italic, strike, spans);
                        i = close + 2;
                        handled = true;
                    }
                }

                if (!handled && run == 1 && CanOpenEmphasis(text, i, end, underscore))
                {
                    var marker = ch.ToString();
                    var close = FindClosing(text, i + 1, end, marker, underscore);
                    if (close > i + 1)
                    {
                        Flush();
                        ParseInlineRange(text, i + 1, close, bold, true, strike, spans);
                        i = close + 1;
                        handled = true;
                    }
                }

                if (!handled)
                {
                    plain.Append(text, i, run);
                    i += run;
                }

                continue;
            }

            plain.Append(ch);
            i++;
        }

        Flush();
    }

    private static bool CanOpenEmphasis(string text, int index, int end, bool underscore)
    {
        if (underscore && index > 0 && IsWordChar(text[index - 1]))
            return false;
        var next = index + 1;
        return next < end && !char.IsWhiteSpace(text[next]);
    }

    private static int FindClosing(string text, int from, int end, string marker, bool underscore)
    {
        if (from >= end || char.IsWhiteSpace(text[from]))
            return -1;

        var index = text.IndexOf(marker, from, end - from, StringComparison.Ordinal);
        while (index > from)
        {
            var after = index + marker.Length;
            var before = text[index - 1];
            var valid = !char.IsWhiteSpace(before);
            if (valid && marker.Length == 1 && !underscore)
            {
                // 单个 * 不能是 ** 或 *** 的一部分
                if (before == marker[0] || (after < end && text[after] == marker[0]))
                    valid = false;
            }

            if (valid && underscore && after < end && IsWordChar(text[after]))
                valid = false;

            if (valid)
                return index;

            var searchFrom = index + 1;
            if (searchFrom >= end)
                return -1;
            index = text.IndexOf(marker, searchFrom, end - searchFrom, StringComparison.Ordinal);
        }

        return -1;
    }

    private static bool IsWordChar(char ch) => char.IsLetterOrDigit(ch);

    private static int CountRun(string text, int index, int end, char ch)
    {
        var p = index;
        while (p < end && text[p] == ch)
            p++;
        return p - index;
    }

    private static int FindCodeClose(string text, int from, int end, int ticks)
    {
        var p = from;
        while (p < end)
        {
            if (text[p] == '`')
            {
                var run = CountRun(text, p, end, '`');
                if (run == ticks)
                    return p;
                p += run;
                continue;
            }

            p++;
        }

        return -1;
    }

    private static bool TryReadLink(string text, int start, int end, out string label, out int nextIndex)
    {
        label = "";
        nextIndex = start;
        var close = -1;
        for (var p = start + 1; p < end; p++)
        {
            if (text[p] == '\\' && p + 1 < end)
            {
                p++;
                continue;
            }

            if (text[p] == '[')
                return false;
            if (text[p] == ']')
            {
                close = p;
                break;
            }
        }

        if (close < 0 || close + 1 >= end || text[close + 1] != '(')
            return false;

        var depth = 0;
        for (var p = close + 2; p < end; p++)
        {
            if (text[p] == '(')
            {
                depth++;
                continue;
            }

            if (text[p] != ')')
                continue;

            if (depth == 0)
            {
                label = text[(start + 1)..close];
                nextIndex = p + 1;
                return label.Length > 0;
            }

            depth--;
        }

        return false;
    }

    private static void AppendSpan(List<MarkdownSpan> spans, MarkdownSpan span)
    {
        if (span.Text.Length == 0)
            return;
        if (spans.Count > 0)
        {
            var last = spans[^1];
            if (last.Bold == span.Bold
                && last.Italic == span.Italic
                && last.Strike == span.Strike
                && last.Code == span.Code)
            {
                spans[^1] = last with { Text = last.Text + span.Text };
                return;
            }
        }

        spans.Add(span);
    }
}
