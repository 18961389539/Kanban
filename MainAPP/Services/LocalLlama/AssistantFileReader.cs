using System.Globalization;
using System.IO;
using System.Text;
using Kanban.Collector.Core.Services;

namespace MainAPP.Services;

public interface IAssistantFileReader
{
    string ReadLog(string dateText, string level, string keyword);

    string ListExports();

    string ReadExport(string name, string keyword);

    string ReadManual(string topic);
}

/// <summary>
/// AI 问答的只读文件工具：运行日志、导出文件和使用手册。
/// 只读程序自己的 Logs、数据目录下的 Exports/Reports 和内置手册，不接受任意路径。
/// </summary>
public sealed class AssistantFileReader : IAssistantFileReader
{
    public const int MaxListedFiles = 40;
    private const int MaxLogBytes = 128 * 1024;
    private const int MaxTextBytes = 256 * 1024;
    private const int OutputBudget = 1400;
    private const int MaxLineChars = 400;
    private const int MaxManualSectionChars = 700;

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".csv", ".tsv", ".json", ".txt", ".md", ".log", ".xml", ".yml", ".yaml",
    };

    private static readonly string[] LogDateFormats =
    [
        "yyyy-MM-dd", "yyyyMMdd", "yyyy/M/d", "yyyy-M-d", "yyyy年M月d日",
    ];

    private readonly AppSettings _settings;
    private readonly string _baseDirectory;
    private readonly string _dataRoot;
    private readonly bool _customBase;

    public AssistantFileReader(AppSettings settings)
        : this(settings, null, null)
    {
    }

    public AssistantFileReader(AppSettings settings, string? baseDirectory, string? dataRoot)
    {
        _settings = settings;
        _customBase = baseDirectory != null;
        _baseDirectory = baseDirectory ?? AppContext.BaseDirectory;
        _dataRoot = dataRoot ?? AppSettings.DataRoot;
    }

    public string ReadLog(string dateText, string level, string keyword)
    {
        var dir = Path.Combine(_baseDirectory, "Logs");
        if (!Directory.Exists(dir))
            return "没有日志目录，还没有日志文件。";
        var files = new DirectoryInfo(dir)
            .GetFiles("kanban_*.log")
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ThenByDescending(file => file.Name, StringComparer.Ordinal)
            .ToList();
        if (files.Count == 0)
            return "日志目录里还没有日志文件。";

        if (!TryResolveLogDate(dateText, out var wanted))
            return "日志日期只支持 今天、昨天、前天 或 yyyy-MM-dd。";

        FileInfo? target = null;
        if (wanted.HasValue)
        {
            var suffix = wanted.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            target = files.FirstOrDefault(file =>
                file.Name.StartsWith("kanban_" + suffix, StringComparison.OrdinalIgnoreCase));
            if (target == null)
                return $"没有 {wanted.Value:yyyy-MM-dd} 的日志。现有日志日期：{string.Join("、", LogDates(files).Take(14))}。";
        }
        else
        {
            target = files[0];
        }

        if (!TryNormalizeLevel(level, out var levelCode, out var levelProblem))
            return levelProblem;

        var text = ReadSlice(target.FullName, tail: true, MaxLogBytes, out _);
        var lines = text.Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.Trim().Length > 0)
            .ToList();
        if (lines.Count == 0)
            return $"日志 {target.Name} 还是空的。";

        IEnumerable<string> matched = lines;
        if (levelCode != null)
            matched = matched.Where(line => line.Contains("[" + levelCode + "]", StringComparison.OrdinalIgnoreCase));
        var key = (keyword ?? "").Trim();
        if (key.Length > 0)
            matched = matched.Where(line => line.Contains(key, StringComparison.OrdinalIgnoreCase));
        var result = matched.Reverse().ToList();

        var filter = new List<string>();
        if (levelCode != null)
            filter.Add("级别 " + levelCode);
        if (key.Length > 0)
            filter.Add("关键词 " + key);
        var suffixText = filter.Count == 0 ? "" : $"（{string.Join("，", filter)}）";
        if (result.Count == 0)
            return $"日志 {target.Name} 没有匹配的记录{suffixText}。";

        var header = $"日志 {target.Name} 最近 {lines.Count} 行中匹配 {result.Count} 行{suffixText}，从新到旧：";
        return Compose(header, result);
    }

    public string ListExports()
    {
        var entries = new List<(string Label, FileInfo File)>();
        foreach (var label in new[] { "Exports", "Reports" })
        {
            var dir = ExportDirectory(label);
            if (!Directory.Exists(dir))
                continue;
            foreach (var file in new DirectoryInfo(dir).EnumerateFiles())
            {
                if ((file.Attributes & FileAttributes.Hidden) != 0)
                    continue;
                entries.Add((label, file));
            }
        }
        if (entries.Count == 0)
            return "导出目录 Exports 和 Reports 里还没有文件。";

        var ordered = entries
            .OrderByDescending(entry => entry.File.LastWriteTimeUtc)
            .ThenBy(entry => entry.File.Name, StringComparer.Ordinal)
            .ToList();
        var header = $"导出文件共 {ordered.Count} 个（按时间从新到旧）：";
        var lines = ordered.Take(MaxListedFiles).Select(entry =>
            $"{entry.Label}/{entry.File.Name}，{SizeText(entry.File.Length)}，{entry.File.LastWriteTime:yyyy-MM-dd HH:mm}");
        var text = Compose(header, lines);
        if (ordered.Count > MaxListedFiles && !text.Contains("后面还有", StringComparison.Ordinal))
            text += $"\n（只列了前 {MaxListedFiles} 个。）";
        return text;
    }

    public string ReadExport(string name, string keyword)
    {
        var raw = (name ?? "").Trim().Replace('\\', '/');
        if (raw.Length == 0)
            return "需要文件名，例如 Exports/xxx.csv。";
        string? label = null;
        var fileName = raw;
        foreach (var candidate in new[] { "Exports", "Reports" })
        {
            if (raw.StartsWith(candidate + "/", StringComparison.OrdinalIgnoreCase))
            {
                label = candidate;
                fileName = raw[(candidate.Length + 1)..];
                break;
            }
        }

        if (!IsSafeFileName(fileName))
            return "文件名无效。只能读导出目录里的文件，文件名不能带路径。";

        FileInfo? found = null;
        foreach (var current in label == null ? new[] { "Exports", "Reports" } : [label])
        {
            var dir = ExportDirectory(current);
            if (!Directory.Exists(dir))
                continue;
            var match = new DirectoryInfo(dir)
                .EnumerateFiles()
                .FirstOrDefault(file => string.Equals(file.Name, fileName, StringComparison.OrdinalIgnoreCase));
            if (match == null)
                continue;
            found = match;
            label = current;
            break;
        }
        if (found == null)
            return $"没有找到导出文件 {raw}。可以先查看导出文件列表。";

        var extension = Path.GetExtension(found.Name);
        var info = $"导出文件 {label}/{found.Name}，{SizeText(found.Length)}，修改于 {found.LastWriteTime:yyyy-MM-dd HH:mm}";
        if (!TextExtensions.Contains(extension))
        {
            var kind = extension.Length > 1 ? extension[1..].ToUpperInvariant() : "未知格式";
            return $"{info}。这是 {kind} 文件，只能看到文件信息，不能读出文字内容。";
        }

        var content = ReadSlice(found.FullName, tail: false, MaxTextBytes, out var clipped);
        var lines = content.Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .ToList();
        var key = (keyword ?? "").Trim();
        if (key.Length > 0)
        {
            var hits = new List<string>();
            for (var i = 0; i < lines.Count; i++)
            {
                if (lines[i].Contains(key, StringComparison.OrdinalIgnoreCase))
                    hits.Add($"{i + 1}: {lines[i]}");
            }
            if (hits.Count == 0)
                return $"{info}。文件里没有包含“{key}”的行。";
            return Compose($"{info}，包含“{key}”的 {hits.Count} 行：", hits);
        }

        var shown = lines.Where(line => line.Trim().Length > 0).ToList();
        if (shown.Count == 0)
            return $"{info}。文件是空的。";
        var header = clipped
            ? $"{info}，文件较大，只读了开头 {shown.Count} 行："
            : $"{info}，共 {shown.Count} 行，开头内容：";
        return Compose(header, shown);
    }

    public string ReadManual(string topic)
    {
        var path = ResolveManualPath();
        if (path == null)
            return "没有找到内置使用手册。";

        var text = File.ReadAllText(path, Encoding.UTF8);
        var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var sections = ParseSections(lines);
        var query = (topic ?? "").Trim();
        if (query.Length == 0)
        {
            var headings = sections
                .Where(section => section.Level is 2 or 3 && section.Heading.Length > 0)
                .Select(section => section.Heading);
            return Compose($"使用手册 {Path.GetFileName(path)} 目录：", headings);
        }

        var matches = FindSections(sections, query);
        if (matches.Count == 0)
        {
            var cleaned = CleanTopic(query);
            if (cleaned.Length >= 2 && !string.Equals(cleaned, query, StringComparison.Ordinal))
                matches = FindSections(sections, cleaned);
        }
        if (matches.Count == 0)
            return $"使用手册里没有找到“{query}”。可以不带 topic 查看目录。";

        var builder = new StringBuilder($"使用手册 {Path.GetFileName(path)} 匹配“{query}”：");
        var shownCount = 0;
        var truncated = false;
        foreach (var section in matches.Take(3))
        {
            var block = (section.Heading.Length > 0 ? section.Heading + "\n" : "") + section.Body;
            block = block.Trim();
            if (block.Length == 0)
                continue;
            if (block.Length > MaxManualSectionChars)
            {
                block = block[..MaxManualSectionChars].TrimEnd() + "…";
                truncated = true;
            }
            if (builder.Length + 2 + block.Length > OutputBudget)
            {
                truncated = true;
                break;
            }
            builder.Append("\n\n").Append(block);
            shownCount++;
        }
        if (shownCount == 0)
            return $"使用手册里没有找到“{query}”。可以不带 topic 查看目录。";
        if (truncated || matches.Count > shownCount)
            builder.Append("\n（手册还有相关内容，未全部列出。）");
        return builder.ToString();
    }

    private string ExportDirectory(string label)
        => Path.Combine(_dataRoot, _settings.ConfigDirectory, label);

    private string? ResolveManualPath()
    {
        var fileName = UserManualLocator.ExpectedFileName(_settings);
        foreach (var dir in new[] { "手册", "Help", "Manual" })
        {
            var candidate = Path.Combine(_baseDirectory, dir, fileName);
            if (File.Exists(candidate))
                return candidate;
        }
        return _customBase ? null : UserManualLocator.Resolve(_settings);
    }

    private static bool TryResolveLogDate(string? text, out DateOnly? date)
    {
        date = null;
        var value = (text ?? "").Trim();
        if (value.Length == 0 || value is "最新" or "最近" or "latest" or "recent")
            return true;
        if (value is "今天" or "today")
        {
            date = DateOnly.FromDateTime(DateTime.Now);
            return true;
        }
        if (value is "昨天" or "yesterday")
        {
            date = DateOnly.FromDateTime(DateTime.Now.AddDays(-1));
            return true;
        }
        if (value is "前天")
        {
            date = DateOnly.FromDateTime(DateTime.Now.AddDays(-2));
            return true;
        }
        if (DateOnly.TryParseExact(value, LogDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            date = parsed;
            return true;
        }
        return false;
    }

    private static bool TryNormalizeLevel(string? text, out string? code, out string problem)
    {
        code = null;
        problem = "";
        var value = (text ?? "").Trim();
        if (value.Length == 0)
            return true;
        code = value.ToUpperInvariant() switch
        {
            "信息" or "INFO" or "INF" or "INFORMATION" => "INF",
            "警告" or "WARN" or "WARNING" or "WRN" => "WRN",
            "错误" or "ERROR" or "ERR" => "ERR",
            "致命" or "FATAL" or "FTL" => "FTL",
            "调试" or "DEBUG" or "DBG" => "DBG",
            "详细" or "VERBOSE" or "TRACE" or "VRB" => "VRB",
            _ => null,
        };
        if (code != null)
            return true;
        problem = "日志级别只支持信息、警告、错误、致命、调试。";
        return false;
    }

    private static IEnumerable<string> LogDates(IEnumerable<FileInfo> files)
    {
        foreach (var file in files)
        {
            var name = Path.GetFileNameWithoutExtension(file.Name);
            if (name.Length == "kanban_".Length + 8
                && name.StartsWith("kanban_", StringComparison.OrdinalIgnoreCase)
                && DateOnly.TryParseExact(name["kanban_".Length..], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                yield return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }

    private static bool IsSafeFileName(string fileName)
        => fileName.Length > 0
            && fileName is not "." and not ".."
            && !fileName.Contains('/')
            && !fileName.Contains("..", StringComparison.Ordinal)
            && fileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static string ReadSlice(string path, bool tail, int maxBytes, out bool clipped)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var length = stream.Length;
        var start = tail ? Math.Max(0, length - maxBytes) : 0L;
        clipped = tail ? start > 0 : length > maxBytes;
        stream.Seek(start, SeekOrigin.Begin);
        var count = (int)Math.Min(maxBytes, length - start);
        var buffer = new byte[count];
        var read = 0;
        while (read < count)
        {
            var chunk = stream.Read(buffer, read, count - read);
            if (chunk <= 0)
                break;
            read += chunk;
        }
        var text = new UTF8Encoding(false).GetString(buffer, 0, read).TrimStart('\ufeff');
        if (clipped && tail)
        {
            var nl = text.IndexOf('\n');
            if (nl >= 0)
                text = text[(nl + 1)..];
        }
        else if (clipped && !tail)
        {
            var nl = text.LastIndexOf('\n');
            if (nl >= 0)
                text = text[..nl];
        }
        return text;
    }

    private static List<ManualSection> ParseSections(IReadOnlyList<string> lines)
    {
        var sections = new List<ManualSection>();
        var heading = "";
        var level = 0;
        var body = new List<string>();

        void Flush()
        {
            if (heading.Length > 0 || body.Any(line => line.Trim().Length > 0))
                sections.Add(new ManualSection(level, heading, string.Join("\n", body).Trim()));
            body.Clear();
        }

        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (trimmed.StartsWith("<!--", StringComparison.Ordinal) || trimmed.StartsWith("![", StringComparison.Ordinal))
                continue;
            if (trimmed.StartsWith('#'))
            {
                var hashes = 0;
                while (hashes < trimmed.Length && trimmed[hashes] == '#')
                    hashes++;
                if (hashes is >= 1 and <= 6 && hashes < trimmed.Length && char.IsWhiteSpace(trimmed[hashes]))
                {
                    Flush();
                    heading = trimmed;
                    level = hashes;
                    continue;
                }
            }
            if (trimmed.Length > 0)
                body.Add(trimmed);
        }
        Flush();
        return sections;
    }

    private static List<ManualSection> FindSections(IReadOnlyList<ManualSection> sections, string term)
    {
        var headingMatches = sections
            .Where(section => section.Heading.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (headingMatches.Count > 0)
            return headingMatches;
        return sections
            .Select((section, index) => (section, index, count: CountOccurrences(section.Heading + "\n" + section.Body, term)))
            .Where(row => row.count > 0)
            .OrderByDescending(row => row.count)
            .ThenBy(row => row.index)
            .Select(row => row.section)
            .ToList();
    }

    private static int CountOccurrences(string text, string term)
    {
        var count = 0;
        var index = 0;
        while (index <= text.Length - term.Length)
        {
            var found = text.IndexOf(term, index, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
                break;
            count++;
            index = found + term.Length;
        }
        return count;
    }

    private static string CleanTopic(string topic)
    {
        var cleaned = topic;
        foreach (var word in new[] { "手册里", "手册中", "请问", "怎么", "如何", "在哪里", "在哪儿", "哪里", "什么", "哪些", "吗", "呢" })
            cleaned = cleaned.Replace(word, "", StringComparison.OrdinalIgnoreCase);
        return cleaned.Trim().Trim('。', '？', '?', '！', '!', '，', ',');
    }

    private static string Compose(string header, IEnumerable<string> lines)
    {
        var builder = new StringBuilder(header);
        var truncated = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0)
                continue;
            if (line.Length > MaxLineChars)
                line = line[..MaxLineChars] + "…";
            if (builder.Length + 1 + line.Length > OutputBudget)
            {
                truncated = true;
                break;
            }
            builder.Append('\n').Append(line);
        }
        if (truncated)
            builder.Append("\n（后面还有，未全部列出。）");
        return builder.ToString();
    }

    private static string SizeText(long bytes)
        => bytes < 1024
            ? $"{bytes} 字节"
            : bytes < 1024 * 1024
                ? $"{bytes / 1024.0:0.0} KB"
                : $"{bytes / (1024.0 * 1024):0.0} MB";

    private sealed record ManualSection(int Level, string Heading, string Body);
}
