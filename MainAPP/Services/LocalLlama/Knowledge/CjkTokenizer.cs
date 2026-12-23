using System.Text;

namespace MainAPP.Services;

/// <summary>
/// 中文友好的全文分词：把每个中日韩字符拆成独立词元、英文数字保持整词，
/// 索引与查询使用同一规则；SQLite FTS5 用 unicode61 分词器对空格分隔的词元建索引，
/// 查询时把关键词转成短语（相邻词元按顺序匹配），即可在完全离线、无额外扩展的情况下支持中文子串检索。
/// </summary>
internal static class CjkTokenizer
{
    private const int MaxTerms = 8;
    private const int MaxPhrases = 24;
    private const int CjkPhraseTokenLimit = 6;
    private const int LatinPhraseTokenLimit = 6;

    public static bool IsCjk(char ch)
        => (ch >= '\u4e00' && ch <= '\u9fff')
           || (ch >= '\u3400' && ch <= '\u4dbf')
           || (ch >= '\uf900' && ch <= '\ufaff')
           || (ch >= '\u3040' && ch <= '\u30ff')
           || (ch >= '\uac00' && ch <= '\ud7af');

    /// <summary>把文本转成以空格分隔的词元串：中日韩字符逐字拆分，其余按字母数字连续成词。</summary>
    public static string Tokenize(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var builder = new StringBuilder(text.Length * 2);
        foreach (var ch in text)
        {
            if (IsCjk(ch))
            {
                builder.Append(' ').Append(ch).Append(' ');
            }
            else if (char.IsLetterOrDigit(ch))
            {
                builder.Append(char.ToLowerInvariant(ch));
            }
            else
            {
                builder.Append(' ');
            }
        }
        return Collapse(builder.ToString());
    }

    public static IReadOnlyList<string> Tokens(string? text)
    {
        var tokenized = Tokenize(text);
        return tokenized.Length == 0 ? [] : tokenized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>把用户输入拆成检索词（按空白与常见标点分隔）。</summary>
    public static IReadOnlyList<string> Terms(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return [];
        var terms = new List<string>();
        var buffer = new StringBuilder();
        foreach (var ch in query)
        {
            if (char.IsWhiteSpace(ch) || char.IsPunctuation(ch) || char.IsSymbol(ch))
            {
                Flush();
                continue;
            }
            buffer.Append(ch);
        }
        Flush();
        return terms;

        void Flush()
        {
            if (buffer.Length == 0)
                return;
            var term = buffer.ToString().Trim();
            buffer.Clear();
            if (term.Length > 0 && terms.Count < MaxTerms && !terms.Contains(term, StringComparer.OrdinalIgnoreCase))
                terms.Add(term);
        }
    }

    /// <summary>
    /// 生成 FTS5 MATCH 表达式：短词按短语精确相邻匹配；较长的中文问句拆成相邻二元组做 OR，
    /// 多组之间用 AND 连接，既保证相关度又不会因为整句连写而完全查不到。
    /// </summary>
    public static string? BuildMatchQuery(string? query)
    {
        var terms = Terms(query);
        if (terms.Count == 0)
            return null;
        var groups = new List<string>();
        var phraseCount = 0;
        foreach (var term in terms)
        {
            var tokens = Tokens(term);
            if (tokens.Count == 0)
                continue;
            var hasCjk = term.Any(IsCjk);
            var limit = hasCjk ? CjkPhraseTokenLimit : LatinPhraseTokenLimit;
            if (tokens.Count <= limit)
            {
                if (phraseCount >= MaxPhrases)
                    break;
                groups.Add(Phrase(tokens, 0, tokens.Count));
                phraseCount++;
                continue;
            }

            var alternatives = new List<string>();
            if (hasCjk)
            {
                for (var i = 0; i + 1 < tokens.Count && phraseCount + alternatives.Count < MaxPhrases; i++)
                {
                    if (IsCjkToken(tokens[i]) || IsCjkToken(tokens[i + 1]))
                        alternatives.Add(Phrase(tokens, i, 2));
                }
            }
            else
            {
                foreach (var token in tokens)
                {
                    if (phraseCount + alternatives.Count >= MaxPhrases)
                        break;
                    alternatives.Add("\"" + token + "\"");
                }
            }
            if (alternatives.Count == 0)
                continue;
            phraseCount += alternatives.Count;
            groups.Add("(" + string.Join(" OR ", alternatives) + ")");
        }
        return groups.Count == 0 ? null : string.Join(" AND ", groups);
    }

    /// <summary>在正文里定位关键词（用于生成摘录）：优先整词，其次中文词前两字。</summary>
    public static int IndexOfTerm(string content, IReadOnlyList<string> terms)
    {
        foreach (var term in terms)
        {
            var index = content.IndexOf(term, StringComparison.OrdinalIgnoreCase);
            if (index >= 0)
                return index;
        }
        foreach (var term in terms)
        {
            var cjk = new string(term.Where(IsCjk).ToArray());
            if (cjk.Length >= 2)
            {
                var index = content.IndexOf(cjk[..2], StringComparison.OrdinalIgnoreCase);
                if (index >= 0)
                    return index;
            }
        }
        return -1;
    }

    private static bool IsCjkToken(string token) => token.Length > 0 && IsCjk(token[0]);

    private static string Phrase(IReadOnlyList<string> tokens, int start, int count)
        => "\"" + string.Join(' ', tokens.Skip(start).Take(count)) + "\"";

    private static string Collapse(string text)
    {
        var builder = new StringBuilder(text.Length);
        var lastSpace = true;
        foreach (var ch in text)
        {
            if (ch == ' ')
            {
                if (!lastSpace)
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
}
