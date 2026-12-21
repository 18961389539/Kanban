using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using MainAPP.Controls;
using Xunit;

namespace MainAPP.Tests.Integration;

/// <summary>AssistantView 气泡里的 Markdown 渲染控件：块结构、样式与流式更新。</summary>
[Collection("WpfUi")]
[Trait("Category", "Integration")]
[Trait("Speed", "Slow")]
[Trait("Requires", "STA")]
public class AssistantMarkdownControlTests : WpfTestHost
{
    public AssistantMarkdownControlTests(WpfStaFixture fixture) : base(fixture) { }

    [Fact]
    public void Render_CommonMarkdown_BuildsExpectedBlocks()
    {
        RunOnSta(_ =>
        {
            var control = new MarkdownTextBlock
            {
                Markdown = string.Join("\n",
                    "# 标题",
                    "",
                    "正文 **粗体** 和 `code`",
                    "",
                    "- 项一",
                    "- 项二",
                    "",
                    "| 列 | 值 |",
                    "| --- | ---: |",
                    "| A | 1 |",
                    "",
                    "```",
                    "var a = 1;",
                    "```",
                    "",
                    "> 引用",
                    "",
                    "---"),
            };

            Assert.Equal(8, control.Children.Count);
            Assert.Empty(BindingErrors);

            var heading = Assert.IsType<TextBlock>(control.Children[0]);
            Assert.Equal(FontWeights.Bold, heading.FontWeight);
            Assert.Equal("标题", TextOf(heading));

            var paragraph = Assert.IsType<TextBlock>(control.Children[1]);
            Assert.Equal("正文 粗体 和 code", TextOf(paragraph));
            var bold = paragraph.Inlines.OfType<Run>().Single(run => run.Text == "粗体");
            Assert.Equal(FontWeights.Bold, bold.FontWeight);
            var code = paragraph.Inlines.OfType<Run>().Single(run => run.Text == "code");
            Assert.Contains("Consolas", code.FontFamily.Source, StringComparison.Ordinal);
            Assert.NotNull(code.Background);

            var list = Assert.IsType<Grid>(control.Children[2]);
            Assert.Equal("•", Assert.IsType<TextBlock>(list.Children[0]).Text);
            Assert.Equal("项一", TextOf(Assert.IsType<TextBlock>(list.Children[1])));

            var table = Assert.IsType<Border>(control.Children[4]);
            var grid = Assert.IsType<Grid>(table.Child);
            Assert.Equal(2, grid.ColumnDefinitions.Count);
            Assert.Equal(2, grid.RowDefinitions.Count);
            var headerCell = Assert.IsType<Border>(grid.Children[0]);
            Assert.Equal("列", TextOf(Assert.IsType<TextBlock>(headerCell.Child)));

            var codeBlock = Assert.IsType<Border>(control.Children[5]);
            Assert.Equal("var a = 1;", Assert.IsType<TextBlock>(codeBlock.Child).Text);

            var quote = Assert.IsType<Border>(control.Children[6]);
            Assert.Equal("引用", TextOf(Assert.IsType<TextBlock>(quote.Child)));

            Assert.IsType<Border>(control.Children[7]);
        });
    }

    [Fact]
    public void Render_EmptyMarkdown_HasNoChildren()
    {
        RunOnSta(_ =>
        {
            var control = new MarkdownTextBlock { Markdown = "" };
            Assert.Empty(control.Children);

            control.Markdown = "   \n  ";
            Assert.Empty(control.Children);
        });
    }

    [Fact]
    public void StreamingUpdate_WhenThrottleDisabled_ReplacesContent()
    {
        var original = MarkdownTextBlock.RebuildIntervalMs;
        MarkdownTextBlock.RebuildIntervalMs = 0;
        try
        {
            RunOnSta(_ =>
            {
                // 未闭合的粗体先按普通文本显示
                var control = new MarkdownTextBlock { Markdown = "**粗" };
                Assert.Equal("**粗", TextOf(Assert.IsType<TextBlock>(Assert.Single(control.Children))));

                // 收尾标记到达后重排成粗体
                control.Markdown = "**粗体** 完成";
                var paragraph = Assert.IsType<TextBlock>(Assert.Single(control.Children));
                Assert.Equal("粗体 完成", TextOf(paragraph));
                Assert.Equal(FontWeights.Bold, paragraph.Inlines.OfType<Run>().First().FontWeight);
            });
        }
        finally
        {
            MarkdownTextBlock.RebuildIntervalMs = original;
        }
    }

    private static string TextOf(TextBlock block)
    {
        var builder = new StringBuilder();
        foreach (var inline in block.Inlines)
        {
            if (inline is Run run)
                builder.Append(run.Text);
            else if (inline is LineBreak)
                builder.Append('\n');
        }

        return builder.ToString();
    }
}
