using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public class AssistantMarkdownTests
{
    // ──────────── 基础与段落 ────────────

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t\n  ")]
    public void Parse_EmptyOrWhitespace_ReturnsNoBlocks(string? markdown)
        => Assert.Empty(AssistantMarkdown.Parse(markdown));

    [Fact]
    public void Parse_PlainText_ProducesSingleParagraph()
    {
        var block = Assert.IsType<MarkdownParagraph>(Assert.Single(AssistantMarkdown.Parse("今天产量正常。")));
        var span = Assert.Single(block.Spans);
        Assert.Equal(new MarkdownSpan("今天产量正常。"), span);
    }

    [Fact]
    public void Parse_ParagraphJoinsSoftLineBreaks_WithNewline()
    {
        var block = Assert.IsType<MarkdownParagraph>(Assert.Single(AssistantMarkdown.Parse("第一行\n第二行")));
        Assert.Equal("第一行\n第二行", Assert.Single(block.Spans).Text);
    }

    [Fact]
    public void Parse_BlankLine_SplitsParagraphs()
    {
        var blocks = AssistantMarkdown.Parse("第一段\n\n第二段");
        Assert.Equal(2, blocks.Count);
        Assert.Equal("第一段", Assert.IsType<MarkdownParagraph>(blocks[0]).Spans[0].Text);
        Assert.Equal("第二段", Assert.IsType<MarkdownParagraph>(blocks[1]).Spans[0].Text);
    }

    // ──────────── 行内样式 ────────────

    [Fact]
    public void ParseInline_BoldItalicStrikeCode()
    {
        var spans = AssistantMarkdown.ParseInline("普通 **粗体** *斜体* ~~删除~~ `code` 结尾");

        Assert.Equal(
            [
                new MarkdownSpan("普通 "),
                new MarkdownSpan("粗体", Bold: true),
                new MarkdownSpan(" "),
                new MarkdownSpan("斜体", Italic: true),
                new MarkdownSpan(" "),
                new MarkdownSpan("删除", Strike: true),
                new MarkdownSpan(" "),
                new MarkdownSpan("code", Code: true),
                new MarkdownSpan(" 结尾"),
            ],
            spans);
    }

    [Fact]
    public void ParseInline_UnderscoreAndTripleStar()
    {
        Assert.Equal(
            [new MarkdownSpan("加粗", Bold: true), new MarkdownSpan(" "), new MarkdownSpan("斜体", Italic: true)],
            AssistantMarkdown.ParseInline("__加粗__ _斜体_"));

        var triple = AssistantMarkdown.ParseInline("***强调***");
        Assert.Equal(new MarkdownSpan("强调", Bold: true, Italic: true), Assert.Single(triple));
    }

    [Fact]
    public void ParseInline_UnderscoreInsideWord_IsLiteral()
    {
        var spans = AssistantMarkdown.ParseInline("snake_case_name 正常");
        Assert.Equal("snake_case_name 正常", Assert.Single(spans).Text);
        Assert.False(spans[0].Italic);
    }

    [Fact]
    public void ParseInline_NestedBoldWithItalic()
    {
        Assert.Equal(
            [
                new MarkdownSpan("粗体 ", Bold: true),
                new MarkdownSpan("斜", Bold: true, Italic: true),
                new MarkdownSpan(" 尾", Bold: true),
            ],
            AssistantMarkdown.ParseInline("**粗体 *斜* 尾**"));
    }

    [Fact]
    public void ParseInline_UnclosedMarkers_StayLiteral()
    {
        Assert.Equal("前缀 **未闭合", Assert.Single(AssistantMarkdown.ParseInline("前缀 **未闭合")).Text);
        Assert.Equal("起点 *斜", Assert.Single(AssistantMarkdown.ParseInline("起点 *斜")).Text);
        Assert.Equal("a ~~删", Assert.Single(AssistantMarkdown.ParseInline("a ~~删")).Text);
        Assert.Equal("a `code", Assert.Single(AssistantMarkdown.ParseInline("a `code")).Text);
    }

    [Fact]
    public void ParseInline_AdjustsLeadingAndTrailingSpaceInsideCode()
    {
        Assert.Equal(new MarkdownSpan("x", Code: true), Assert.Single(AssistantMarkdown.ParseInline("` x `")));
        Assert.Equal(new MarkdownSpan(" x ", Code: true), Assert.Single(AssistantMarkdown.ParseInline("`  x  `")));
    }

    [Fact]
    public void ParseInline_BackslashEscapes()
    {
        Assert.Equal("*字面*", Assert.Single(AssistantMarkdown.ParseInline(@"\*字面\*")).Text);
        Assert.Equal("a|b", Assert.Single(AssistantMarkdown.ParseInline(@"a\|b")).Text);
    }

    [Fact]
    public void ParseInline_LinksAndImages_ShowTextOnly()
    {
        Assert.Equal("来源", Assert.Single(AssistantMarkdown.ParseInline("[来源](https://example.com/a(b))")).Text);
        Assert.Equal("示意图", Assert.Single(AssistantMarkdown.ParseInline("![示意图](https://example.com/a.png)")).Text);
        // 非法/未闭合链接按普通文本
        Assert.Contains("[未闭合", Assert.Single(AssistantMarkdown.ParseInline("[未闭合](https://example.com")).Text);
    }

    // ──────────── 标题/分割线/代码块 ────────────

    [Fact]
    public void Parse_Headings_AllLevels_AndTrailingHashes()
    {
        var blocks = AssistantMarkdown.Parse("# 一级 ##\n## 二级\n### 三级\n#### 四级\n##### 五级\n###### 六级");

        Assert.Equal(6, blocks.Count);
        for (var i = 0; i < blocks.Count; i++)
        {
            var heading = Assert.IsType<MarkdownHeading>(blocks[i]);
            Assert.Equal(i + 1, heading.Level);
        }

        Assert.Equal("一级", Assert.IsType<MarkdownHeading>(blocks[0]).Spans[0].Text);
        Assert.Equal("二级", Assert.IsType<MarkdownHeading>(blocks[1]).Spans[0].Text);
    }

    [Fact]
    public void Parse_HashWithoutSpace_IsParagraph()
    {
        var block = Assert.IsType<MarkdownParagraph>(Assert.Single(AssistantMarkdown.Parse("#不是标题")));
        Assert.Equal("#不是标题", block.Spans[0].Text);
    }

    [Fact]
    public void Parse_Rules()
    {
        var blocks = AssistantMarkdown.Parse("---\n***\n___\n- - -");
        Assert.Equal(4, blocks.Count);
        Assert.All(blocks, block => Assert.IsType<MarkdownRule>(block));
    }

    [Fact]
    public void Parse_FencedCodeBlock_KeepsIndentAndBlankLines()
    {
        var blocks = AssistantMarkdown.Parse("```csharp\nvar a = 1;\n\n  var b = 2;\n```");
        var code = Assert.IsType<MarkdownCodeBlock>(Assert.Single(blocks));
        Assert.Equal("csharp", code.Language);
        Assert.Equal("var a = 1;\n\n  var b = 2;", code.Code);
    }

    [Fact]
    public void Parse_TildeFence_AlsoWorks()
    {
        var code = Assert.IsType<MarkdownCodeBlock>(Assert.Single(AssistantMarkdown.Parse("~~~\ncode\n~~~")));
        Assert.Equal("code", code.Code);
    }

    [Fact]
    public void Parse_UnclosedFence_DegradesToPlainText()
    {
        var block = Assert.IsType<MarkdownParagraph>(Assert.Single(AssistantMarkdown.Parse("```\nabc\n**不解析**")));
        Assert.Equal("```\nabc\n**不解析**", Assert.Single(block.Spans).Text);
    }

    [Fact]
    public void Parse_InlineTripleBacktick_IsNotFence()
    {
        var block = Assert.IsType<MarkdownParagraph>(Assert.Single(AssistantMarkdown.Parse("```行内```")));
        Assert.Equal("行内", Assert.Single(block.Spans).Text);
        Assert.True(block.Spans[0].Code);
    }

    // ──────────── 列表/引用/表格 ────────────

    [Fact]
    public void Parse_Lists_KeepMarkersAndLevels()
    {
        var blocks = AssistantMarkdown.Parse("- 第一项\n- 第二项\n  - 子项\n1. 甲\n2. 乙");

        Assert.Equal(5, blocks.Count);
        Assert.Equal(("•", 0, "第一项"), DescribeItem(blocks[0]));
        Assert.Equal(("•", 0, "第二项"), DescribeItem(blocks[1]));
        Assert.Equal(("•", 1, "子项"), DescribeItem(blocks[2]));
        Assert.Equal(("1.", 0, "甲"), DescribeItem(blocks[3]));
        Assert.Equal(("2.", 0, "乙"), DescribeItem(blocks[4]));
    }

    [Fact]
    public void Parse_ListItem_KeepsContinuationLines()
    {
        var list = Assert.IsType<MarkdownListItem>(Assert.Single(AssistantMarkdown.Parse("- 第一行\n  续行")));
        Assert.Equal("第一行\n续行", Assert.Single(list.Spans).Text);
    }

    [Fact]
    public void Parse_Quote_MergesLinesAndFormatsInline()
    {
        var quote = Assert.IsType<MarkdownQuote>(Assert.Single(AssistantMarkdown.Parse("> 第一行\n> **第二行**\n>> 继续")));
        Assert.Equal("第一行\n", quote.Spans[0].Text);
        Assert.Equal(new MarkdownSpan("第二行", Bold: true), quote.Spans[1]);
        Assert.Equal("\n继续", quote.Spans[2].Text);
    }

    [Fact]
    public void Parse_Table_HeaderAlignsRowsAndEscapedPipe()
    {
        var table = Assert.IsType<MarkdownTable>(Assert.Single(AssistantMarkdown.Parse(
            "| 设备 | 状态 | 产量 |\n| :--- | :---: | ---: |\n| 1号机 | 运行 | 120 |\n| 2号机 | `a|b` |")));

        Assert.Equal([MarkdownAlign.Left, MarkdownAlign.Center, MarkdownAlign.Right], table.Aligns);
        Assert.Equal(3, table.Rows.Count);
        Assert.Equal("设备", table.Rows[0][0].Spans[0].Text);
        Assert.Equal("运行", table.Rows[1][1].Spans[0].Text);
        Assert.Equal("120", table.Rows[1][2].Spans[0].Text);
        // 行尾缺格补空单元，列数稳定；行内代码里的竖线不切列
        Assert.Equal(3, table.Rows[2].Count);
        Assert.Empty(table.Rows[2][2].Spans);
        Assert.Equal("a|b", table.Rows[2][1].Spans[0].Text);
        Assert.True(table.Rows[2][1].Spans[0].Code);
    }

    [Fact]
    public void Parse_Table_EscapedPipeInPlainCell()
    {
        var table = Assert.IsType<MarkdownTable>(Assert.Single(AssistantMarkdown.Parse(
            "| 项 | 值 |\n| --- | --- |\n| 组合 | a\\|b |")));

        Assert.Equal(2, table.Rows[1].Count);
        Assert.Equal("a|b", table.Rows[1][1].Spans[0].Text);
        Assert.False(table.Rows[1][1].Spans[0].Code);
    }

    [Fact]
    public void Parse_PipeLineWithoutSeparator_IsNotTable()
    {
        var block = Assert.IsType<MarkdownParagraph>(Assert.Single(AssistantMarkdown.Parse("产量 | 备注\n没有分隔行")));
        Assert.Equal("产量 | 备注\n没有分隔行", Assert.Single(block.Spans).Text);
    }

    // ──────────── 系统提示词 ────────────

    [Fact]
    public void FullSystem_KeepsBasePrompt_AndAddsFormatGuide()
    {
        Assert.Equal("你是这块生产看板的问答助手。需要数据时自己调用工具。", AssistantPrompt.System);
        Assert.Contains("Markdown", AssistantPrompt.FullSystem, StringComparison.Ordinal);
        Assert.Contains("不要输出 HTML", AssistantPrompt.FullSystem, StringComparison.Ordinal);
        Assert.Contains("render_chart", AssistantPrompt.FullSystem, StringComparison.Ordinal);
        Assert.StartsWith(AssistantPrompt.System, AssistantPrompt.FullSystem, StringComparison.Ordinal);
    }

    private static (string Marker, int Level, string Text) DescribeItem(MarkdownBlock block)
    {
        var item = Assert.IsType<MarkdownListItem>(block);
        return (item.Marker, item.Level, string.Concat(item.Spans.Select(span => span.Text)));
    }
}
