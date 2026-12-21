using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using MainAPP.Services;

namespace MainAPP.Controls;

/// <summary>
/// 助手回答气泡正文的轻量 Markdown 渲染控件：标题、粗/斜/删除线、行内代码、代码块、
/// 有序/无序列表、引用、表格与分割线；不解析 HTML，链接只显示文字。
/// 流式输出时增量文本按固定间隔节流重排，避免每个字符重建整篇版面。
/// </summary>
public class MarkdownTextBlock : StackPanel
{
    public static readonly DependencyProperty MarkdownProperty = DependencyProperty.Register(
        nameof(Markdown),
        typeof(string),
        typeof(MarkdownTextBlock),
        new PropertyMetadata("", OnMarkdownChanged));

    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(
        nameof(Foreground),
        typeof(Brush),
        typeof(MarkdownTextBlock),
        new PropertyMetadata(null, OnVisualChanged));

    public static readonly DependencyProperty FontSizeProperty = DependencyProperty.Register(
        nameof(FontSize),
        typeof(double),
        typeof(MarkdownTextBlock),
        new PropertyMetadata(14d, OnVisualChanged));

    private static readonly FontFamily CodeFont = new("Consolas, Cascadia Mono, Courier New");

    /// <summary>流式增量最短重排间隔（毫秒）。测试可置 0 关闭节流。</summary>
    internal static int RebuildIntervalMs { get; set; } = 80;

    private readonly DispatcherTimer _rebuildTimer;
    private DateTime _lastBuild = DateTime.MinValue;

    public MarkdownTextBlock()
    {
        _rebuildTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(Math.Max(1, RebuildIntervalMs)),
            DispatcherPriority.Background,
            (_, _) =>
            {
                _rebuildTimer.Stop();
                Rebuild();
            },
            Dispatcher);
        _rebuildTimer.Stop();
    }

    public string Markdown
    {
        get => (string)GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    public Brush? Foreground
    {
        get => (Brush?)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    private static void OnMarkdownChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((MarkdownTextBlock)d).ScheduleRebuild();

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((MarkdownTextBlock)d).ScheduleRebuild();

    /// <summary>距上次重排已满间隔就立即重排，否则延后一次（多次增量合并成一次重排）。</summary>
    private void ScheduleRebuild()
    {
        var elapsed = (DateTime.UtcNow - _lastBuild).TotalMilliseconds;
        if (elapsed >= RebuildIntervalMs)
        {
            _rebuildTimer.Stop();
            Rebuild();
            return;
        }

        if (!_rebuildTimer.IsEnabled)
        {
            _rebuildTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, RebuildIntervalMs - elapsed));
            _rebuildTimer.Start();
        }
    }

    private void Rebuild()
    {
        _lastBuild = DateTime.UtcNow;
        Children.Clear();

        var blocks = AssistantMarkdown.Parse(Markdown);
        if (blocks.Count == 0)
            return;

        var theme = ResolveTheme();
        for (var index = 0; index < blocks.Count; index++)
        {
            var element = CreateBlock(blocks[index], theme);
            if (index == 0)
                element.Margin = WithTop(element.Margin, 0);
            if (index == blocks.Count - 1)
                element.Margin = WithBottom(element.Margin, 0);
            Children.Add(element);
        }
    }

    private RenderTheme ResolveTheme()
    {
        var primary = Foreground
            ?? TryFindResource("PrimaryTextBrush") as Brush
            ?? Brushes.White;
        var fallback = TryFindResource("SecondaryTextBrush") as Brush ?? primary;
        return new RenderTheme(
            Primary: primary,
            Secondary: fallback,
            Border: TryFindResource("BorderBrush") as Brush ?? fallback,
            Accent: TryFindResource("PrimaryBrush") as Brush ?? primary,
            CodeBackground: TryFindResource("HoverBrush") as Brush
                ?? TryFindResource("SecondaryRegionBrush") as Brush
                ?? Brushes.Transparent,
            HeaderBackground: TryFindResource("SecondaryRegionBrush") as Brush ?? Brushes.Transparent,
            FontSize: FontSize > 0 ? FontSize : 14d);
    }

    private FrameworkElement CreateBlock(MarkdownBlock block, RenderTheme theme) => block switch
    {
        MarkdownHeading heading => CreateHeading(heading, theme),
        MarkdownParagraph paragraph => CreateParagraph(paragraph, theme),
        MarkdownCodeBlock code => CreateCodeBlock(code, theme),
        MarkdownListItem item => CreateListItem(item, theme),
        MarkdownQuote quote => CreateQuote(quote, theme),
        MarkdownTable table => CreateTable(table, theme),
        MarkdownRule => CreateRule(theme),
        _ => CreateParagraph(new MarkdownParagraph([]), theme),
    };

    private TextBlock CreateHeading(MarkdownHeading heading, RenderTheme theme)
    {
        var size = heading.Level switch
        {
            1 => theme.FontSize + 5,
            2 => theme.FontSize + 3,
            3 => theme.FontSize + 1,
            _ => theme.FontSize,
        };
        var text = CreateTextBlock(size, theme.Primary, Math.Round(size * 1.45, 1));
        text.FontWeight = FontWeights.Bold;
        AddInlines(text, heading.Spans, forceBold: true, theme);
        text.Margin = new Thickness(0, heading.Level <= 2 ? 10 : 8, 0, 4);
        return text;
    }

    private TextBlock CreateParagraph(MarkdownParagraph paragraph, RenderTheme theme)
    {
        var text = CreateTextBlock(theme.FontSize, theme.Primary, Math.Round(theme.FontSize * 1.57, 1));
        AddInlines(text, paragraph.Spans, forceBold: false, theme);
        text.Margin = new Thickness(0, 0, 0, 6);
        return text;
    }

    private Border CreateCodeBlock(MarkdownCodeBlock code, RenderTheme theme)
    {
        var text = new TextBlock
        {
            FontFamily = CodeFont,
            FontSize = Math.Max(11, theme.FontSize - 0.5),
            Foreground = theme.Primary,
            Text = code.Code,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = Math.Round(Math.Max(17, theme.FontSize * 1.5), 1),
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        return new Border
        {
            Background = theme.CodeBackground,
            BorderBrush = theme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(9, 7, 9, 7),
            Margin = new Thickness(0, 2, 0, 6),
            Child = text,
        };
    }

    private Grid CreateListItem(MarkdownListItem item, RenderTheme theme)
    {
        var grid = new Grid { Margin = new Thickness(Math.Min(item.Level, 5) * 16, 0, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var marker = new TextBlock
        {
            Text = item.Marker,
            FontSize = theme.FontSize,
            Foreground = theme.Secondary,
            LineHeight = Math.Round(theme.FontSize * 1.57, 1),
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Margin = new Thickness(0, 0, 8, 0),
            MinWidth = item.Marker.Length > 1 ? 22 : 14,
        };
        Grid.SetColumn(marker, 0);

        var content = CreateTextBlock(theme.FontSize, theme.Primary, Math.Round(theme.FontSize * 1.57, 1));
        AddInlines(content, item.Spans, forceBold: false, theme);
        Grid.SetColumn(content, 1);

        grid.Children.Add(marker);
        grid.Children.Add(content);
        return grid;
    }

    private Border CreateQuote(MarkdownQuote quote, RenderTheme theme)
    {
        var text = CreateTextBlock(theme.FontSize, theme.Secondary, Math.Round(theme.FontSize * 1.57, 1));
        AddInlines(text, quote.Spans, forceBold: false, theme);
        return new Border
        {
            BorderBrush = theme.Accent,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(10, 0, 0, 0),
            Margin = new Thickness(0, 2, 0, 6),
            Child = text,
        };
    }

    private Border CreateTable(MarkdownTable table, RenderTheme theme)
    {
        var rows = table.Rows;
        var columns = table.Aligns.Count;
        var grid = new Grid();
        for (var c = 0; c < columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < rows.Count; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (var r = 0; r < rows.Count; r++)
        {
            var cells = rows[r];
            for (var c = 0; c < columns; c++)
            {
                var spans = c < cells.Count ? cells[c].Spans : [];
                var text = CreateTextBlock(theme.FontSize, theme.Primary, Math.Round(theme.FontSize * 1.5, 1));
                text.TextAlignment = table.Aligns[c] switch
                {
                    MarkdownAlign.Center => TextAlignment.Center,
                    MarkdownAlign.Right => TextAlignment.Right,
                    _ => TextAlignment.Left,
                };
                AddInlines(text, spans, forceBold: r == 0, theme);

                var holder = new Border
                {
                    Background = r == 0 ? theme.HeaderBackground : Brushes.Transparent,
                    BorderBrush = theme.Border,
                    BorderThickness = new Thickness(0, 0, c < columns - 1 ? 1 : 0, r < rows.Count - 1 ? 1 : 0),
                    Padding = new Thickness(8, 4, 8, 4),
                    Child = text,
                };
                Grid.SetRow(holder, r);
                Grid.SetColumn(holder, c);
                grid.Children.Add(holder);
            }
        }

        return new Border
        {
            BorderBrush = theme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(0, 2, 0, 6),
            Child = grid,
        };
    }

    private static Border CreateRule(RenderTheme theme) => new()
    {
        Height = 1,
        Background = theme.Border,
        Opacity = 0.7,
        Margin = new Thickness(0, 8, 0, 8),
    };

    private static TextBlock CreateTextBlock(double fontSize, Brush foreground, double lineHeight) => new()
    {
        FontSize = fontSize,
        Foreground = foreground,
        TextWrapping = TextWrapping.Wrap,
        LineHeight = lineHeight,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
    };

    private static void AddInlines(TextBlock target, IReadOnlyList<MarkdownSpan> spans, bool forceBold, RenderTheme theme)
    {
        foreach (var span in spans)
        {
            var parts = span.Text.Split('\n');
            for (var p = 0; p < parts.Length; p++)
            {
                if (p > 0)
                    target.Inlines.Add(new LineBreak());
                if (parts[p].Length == 0)
                    continue;

                var run = new Run(parts[p])
                {
                    FontWeight = forceBold || span.Bold ? FontWeights.Bold : FontWeights.Normal,
                    FontStyle = span.Italic ? FontStyles.Italic : FontStyles.Normal,
                };
                if (span.Strike)
                    run.TextDecorations = TextDecorations.Strikethrough;
                if (span.Code)
                {
                    run.FontFamily = CodeFont;
                    run.Background = theme.CodeBackground;
                }

                target.Inlines.Add(run);
            }
        }
    }

    private static Thickness WithTop(Thickness margin, double top) => new(margin.Left, top, margin.Right, margin.Bottom);

    private static Thickness WithBottom(Thickness margin, double bottom) => new(margin.Left, margin.Top, margin.Right, bottom);

    private sealed record RenderTheme(
        Brush Primary,
        Brush Secondary,
        Brush Border,
        Brush Accent,
        Brush CodeBackground,
        Brush HeaderBackground,
        double FontSize);
}
