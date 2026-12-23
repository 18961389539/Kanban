using System.Text;

namespace MainAPP.Services;

/// <summary>
/// 按章节（块）与长度切分索引片段：每个提取块单独切，不跨页/跨章节，
/// 这样每条片段都能精确标注页码或章节；超长段落按最大长度带重叠硬切。
/// </summary>
internal static class KnowledgeChunker
{
    public const int MaxChunkChars = 600;
    public const int OverlapChars = 80;

    public static IReadOnlyList<KnowledgeChunkDraft> Chunk(IReadOnlyList<KnowledgeExtractedBlock> blocks)
    {
        var drafts = new List<KnowledgeChunkDraft>();
        var index = 0;
        foreach (var block in blocks)
        {
            var paragraphs = block.Text
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Length > 0);
            var buffer = new StringBuilder();

            void Add(string content)
            {
                var text = content.Trim();
                if (text.Length == 0)
                    return;
                drafts.Add(new KnowledgeChunkDraft(index++, block.PageNumber, block.Section ?? "", text));
            }

            void Flush()
            {
                if (buffer.Length == 0)
                    return;
                var text = buffer.ToString();
                buffer.Clear();
                Add(text);
            }

            foreach (var paragraph in paragraphs)
            {
                if (paragraph.Length > MaxChunkChars)
                {
                    Flush();
                    var step = MaxChunkChars - OverlapChars;
                    for (var start = 0; start < paragraph.Length; start += step)
                    {
                        var length = Math.Min(MaxChunkChars, paragraph.Length - start);
                        Add(paragraph.Substring(start, length));
                        if (start + length >= paragraph.Length)
                            break;
                    }
                    continue;
                }
                if (buffer.Length > 0 && buffer.Length + 1 + paragraph.Length > MaxChunkChars)
                    Flush();
                if (buffer.Length > 0)
                    buffer.Append('\n');
                buffer.Append(paragraph);
            }
            Flush();
        }
        return drafts;
    }
}
