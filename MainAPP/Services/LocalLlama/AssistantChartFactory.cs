using System.Globalization;
using System.Text.Json;
using MainAPP.Models;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;

namespace MainAPP.Services;

/// <summary>
/// 把模型在 render_chart 工具里给出的图表描述转成 OxyPlot 的 PlotModel。
/// 只负责成图与结构校验：数值由模型从本次查询结果里取，这里不查库。
/// </summary>
public static class AssistantChartFactory
{
    public const string ToolName = "render_chart";
    public const int MaxPoints = 60;
    public const int MaxSeries = 6;
    public const int MaxTitleChars = 60;

    private static readonly OxyColor[] SeriesColors =
    [
        ChartPalette.Ok,
        ChartPalette.Run,
        ChartPalette.Pause,
        ChartPalette.Alarm,
        ChartPalette.Secondary,
        ChartPalette.Base,
    ];

    /// <summary>
    /// 解析工具参数并成图。成功时 model 非空、message 是给模型看的成功回执；
    /// 失败时 model 为空、message 说明哪里不合法（模型可据此重试）。
    /// </summary>
    public static bool TryBuild(string? argumentsJson, out PlotModel? model, out string message)
    {
        model = null;
        if (!TryRead(argumentsJson, out var spec, out var problem))
        {
            message = "图表没有生成：" + problem;
            return false;
        }

        model = spec.Kind switch
        {
            "pie" => BuildPie(spec),
            "bar" => BuildBar(spec),
            _ => BuildLine(spec),
        };
        var kindName = spec.Kind switch
        {
            "pie" => "饼图",
            "bar" => "柱状图",
            _ => "折线图",
        };
        var title = spec.Title.Length > 0 ? "《" + spec.Title + "》" : "";
        message = $"已生成{kindName}{title}：{spec.Labels.Count} 个类目，{spec.Series.Count} 个序列。";
        return true;
    }

    /// <summary>工具执行回执（给模型的结果文本，不直接显示在界面上）。</summary>
    public static string Describe(string? argumentsJson)
    {
        TryBuild(argumentsJson, out _, out var message);
        return message;
    }

    private sealed record ChartSeriesData(string Name, IReadOnlyList<double> Values);

    private sealed record ChartSpec(string Kind, string Title, IReadOnlyList<string> Labels, IReadOnlyList<ChartSeriesData> Series);

    // ──────────── 参数解析与校验 ────────────

    private static bool TryRead(string? argumentsJson, out ChartSpec spec, out string problem)
    {
        spec = null!;
        problem = "";
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            problem = "没有收到图表参数。";
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(argumentsJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                problem = "参数必须是 JSON 对象。";
                return false;
            }

            var kind = ReadText(root, "type").Trim().ToLowerInvariant() switch
            {
                "line" or "折线图" => "line",
                "bar" or "column" or "柱状图" or "条形图" => "bar",
                "pie" or "doughnut" or "饼图" or "环形图" => "pie",
                _ => "",
            };
            if (kind.Length == 0)
            {
                problem = "type 只能是 line、bar 或 pie。";
                return false;
            }

            var title = ReadText(root, "title").Trim();
            if (title.Length > MaxTitleChars)
                title = title[..MaxTitleChars];

            if (!TryReadLabels(root, out var labels, out problem))
                return false;
            if (!TryReadSeries(root, kind, labels.Count, out var series, out problem))
                return false;

            spec = new ChartSpec(kind, title, labels, series);
            return true;
        }
        catch (JsonException)
        {
            problem = "参数不是有效的 JSON。";
            return false;
        }
    }

    /// <summary>
    /// 读 labels。既接受真正的 JSON 数组，也接受被包成字符串的 JSON 数组
    /// （工具参数声明的类型是 string，模型常把数组序列化后放进来）。
    /// </summary>
    private static bool TryReadLabels(JsonElement root, out List<string> labels, out string problem)
    {
        labels = [];
        problem = "";
        if (!root.TryGetProperty("labels", out var element))
        {
            problem = "缺少 labels。";
            return false;
        }

        using var array = OpenArray(element);
        if (array != null)
        {
            foreach (var item in array.RootElement.EnumerateArray())
            {
                var text = item.ValueKind switch
                {
                    JsonValueKind.String => item.GetString() ?? "",
                    JsonValueKind.Number => item.GetRawText(),
                    _ => "",
                };
                labels.Add(text.Trim());
            }
        }
        else if (element.ValueKind == JsonValueKind.String)
        {
            // 容错：模型写成 "08:00,09:00" 这样逗号分隔的纯文本
            labels.AddRange((element.GetString() ?? "").Split(
                [',', '，', '、'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        if (labels.Count == 0)
        {
            problem = "labels 不能为空。";
            labels = [];
            return false;
        }

        if (labels.Count > MaxPoints)
        {
            problem = $"labels 最多 {MaxPoints} 个类目，现在有 {labels.Count} 个，请先汇总。";
            labels = [];
            return false;
        }

        if (labels.Any(string.IsNullOrEmpty))
        {
            problem = "labels 里有空类目。";
            labels = [];
            return false;
        }

        return true;
    }

    private static bool TryReadSeries(
        JsonElement root,
        string kind,
        int labelCount,
        out List<ChartSeriesData> series,
        out string problem)
    {
        series = [];
        problem = "";
        if (!root.TryGetProperty("series", out var element))
        {
            problem = "缺少 series。";
            return false;
        }

        using var array = OpenArray(element);
        if (array == null)
        {
            problem = "series 需要 JSON 数组，每项形如 {\"name\":\"产量\",\"values\":[10,20]}。";
            return false;
        }

        var index = 0;
        foreach (var item in array.RootElement.EnumerateArray())
        {
            index++;
            if (item.ValueKind != JsonValueKind.Object)
            {
                problem = "series 的每一项都要是 {\"name\":...,\"values\":[...]}。";
                return false;
            }

            var name = ReadText(item, "name").Trim();
            if (name.Length == 0)
                name = "序列" + index.ToString(CultureInfo.InvariantCulture);

            if (!item.TryGetProperty("values", out var valuesElement))
            {
                problem = $"序列「{name}」缺少 values。";
                return false;
            }

            if (!TryReadValues(valuesElement, name, out var values, out problem))
                return false;

            if (values.Count != labelCount)
            {
                problem = $"序列「{name}」有 {values.Count} 个数值，和 {labelCount} 个类目对不上。";
                return false;
            }

            series.Add(new ChartSeriesData(name, values));
        }

        if (series.Count == 0)
        {
            problem = "series 不能为空。";
            return false;
        }

        if (series.Count > MaxSeries)
        {
            problem = $"series 最多 {MaxSeries} 个序列。";
            return false;
        }

        if (kind == "pie")
        {
            if (series.Count != 1)
            {
                problem = "饼图只支持一个序列。";
                series = [];
                return false;
            }

            var values = series[0].Values;
            if (values.Any(value => value < 0))
            {
                problem = "饼图的数值不能是负数。";
                series = [];
                return false;
            }

            if (values.Sum() <= 0)
            {
                problem = "饼图的数值合计要大于 0。";
                series = [];
                return false;
            }
        }

        return true;
    }

    private static bool TryReadValues(
        JsonElement element,
        string seriesName,
        out List<double> values,
        out string problem)
    {
        values = [];
        problem = "";
        var source = element;
        JsonDocument? inner = null;
        try
        {
            if (element.ValueKind == JsonValueKind.String)
            {
                // 模型偶尔把数值数组再包一层字符串
                try
                {
                    inner = JsonDocument.Parse(element.GetString() ?? "");
                    source = inner.RootElement.Clone();
                }
                catch (JsonException)
                {
                    problem = $"序列「{seriesName}」的 values 不是有效的数值数组。";
                    return false;
                }
            }

            if (source.ValueKind != JsonValueKind.Array)
            {
                problem = $"序列「{seriesName}」的 values 需要是数值数组。";
                return false;
            }

            foreach (var item in source.EnumerateArray())
            {
                double number;
                if (item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out var parsed))
                    number = parsed;
                else if (item.ValueKind == JsonValueKind.String
                    && double.TryParse(item.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var textNumber))
                    number = textNumber;
                else
                {
                    problem = $"序列「{seriesName}」里有不是数字的值。";
                    return false;
                }

                if (double.IsNaN(number) || double.IsInfinity(number))
                {
                    problem = $"序列「{seriesName}」里有无效的数值。";
                    return false;
                }

                values.Add(number);
            }

            return true;
        }
        finally
        {
            inner?.Dispose();
        }
    }

    /// <summary>把数组值的两种写法（原生数组 / JSON 字符串）统一成可枚举的数组文档。</summary>
    private static JsonDocument? OpenArray(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
            return JsonDocument.Parse(element.GetRawText());
        if (element.ValueKind != JsonValueKind.String)
            return null;
        var raw = element.GetString();
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        try
        {
            var document = JsonDocument.Parse(raw);
            if (document.RootElement.ValueKind == JsonValueKind.Array)
                return document;
            document.Dispose();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string ReadText(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    // ──────────── PlotModel 构建（深色主题与 ChartService 保持一致） ────────────

    private static PlotModel CreateModel(string? title)
    {
        var model = new PlotModel
        {
            Title = string.IsNullOrEmpty(title) ? null : title,
            Background = OxyColors.Transparent,
            PlotAreaBackground = OxyColors.Transparent,
            TitleColor = ChartPalette.Text,
            TextColor = ChartPalette.Text,
            // 中文渲染：与 ChartService 一致，SkiaSharp 无字体回退，需显式指定雅黑
            DefaultFont = "Microsoft YaHei",
            Padding = new OxyThickness(4),
        };
        return model;
    }

    private static void AddLegend(PlotModel model)
    {
        model.Legends.Add(new Legend
        {
            LegendBackground = ChartPalette.LegendBackground,
            LegendBorder = ChartPalette.Grid,
            LegendTextColor = ChartPalette.Text,
            LegendPosition = LegendPosition.TopRight,
            LegendPlacement = LegendPlacement.Outside,
        });
    }

    private static LinearAxis CreateValueAxis(AxisPosition position)
    {
        return new LinearAxis
        {
            Position = position,
            TicklineColor = ChartPalette.Grid,
            MajorGridlineColor = ChartPalette.Grid,
            MajorGridlineStyle = LineStyle.Solid,
            MinorGridlineStyle = LineStyle.None,
            AxislineColor = ChartPalette.Grid,
            TitleColor = ChartPalette.Text,
            TextColor = ChartPalette.Text,
        };
    }

    private static CategoryAxis CreateCategoryAxis(IReadOnlyList<string> labels, AxisPosition position)
    {
        return new CategoryAxis
        {
            Position = position,
            ItemsSource = labels.ToList(),
            TicklineColor = ChartPalette.Grid,
            MajorGridlineStyle = LineStyle.None,
            AxislineColor = ChartPalette.Grid,
            TitleColor = ChartPalette.Text,
            TextColor = ChartPalette.Text,
            Angle = position == AxisPosition.Bottom && labels.Any(label => label.Length > 6) ? -30 : 0,
        };
    }

    private static PlotModel BuildLine(ChartSpec spec)
    {
        var model = CreateModel(spec.Title);
        AddLegend(model);

        var categoryAxis = CreateCategoryAxis(spec.Labels, AxisPosition.Bottom);
        var valueAxis = CreateValueAxis(AxisPosition.Left);
        model.Axes.Add(categoryAxis);
        model.Axes.Add(valueAxis);

        for (var i = 0; i < spec.Series.Count; i++)
        {
            var data = spec.Series[i];
            var color = SeriesColors[i % SeriesColors.Length];
            var series = new LineSeries
            {
                Title = data.Name,
                Color = color,
                StrokeThickness = 2,
                MarkerType = MarkerType.Circle,
                MarkerSize = 3,
                MarkerFill = color,
                MarkerStroke = color,
            };
            for (var point = 0; point < data.Values.Count; point++)
                series.Points.Add(new DataPoint(point, data.Values[point]));
            model.Series.Add(series);
        }

        return model;
    }

    private static PlotModel BuildBar(ChartSpec spec)
    {
        var model = CreateModel(spec.Title);
        AddLegend(model);

        // 类目轴在左侧时索引 0 落在最下方；把类目倒过来排，第一项就显示在最上面，和模型给的顺序一致
        var labels = spec.Labels.Reverse().ToList();
        var categoryAxis = CreateCategoryAxis(labels, AxisPosition.Left);
        categoryAxis.Key = "category";
        var valueAxis = CreateValueAxis(AxisPosition.Bottom);
        valueAxis.Key = "value";
        model.Axes.Add(categoryAxis);
        model.Axes.Add(valueAxis);

        for (var i = 0; i < spec.Series.Count; i++)
        {
            var data = spec.Series[i];
            var color = SeriesColors[i % SeriesColors.Length];
            var series = new BarSeries
            {
                Title = data.Name,
                FillColor = color,
                StrokeColor = color,
                XAxisKey = valueAxis.Key,
                YAxisKey = categoryAxis.Key,
                BarWidth = spec.Series.Count > 1 ? 0.9 : 0.6,
            };
            foreach (var value in data.Values.Reverse())
                series.Items.Add(new BarItem { Value = value });
            model.Series.Add(series);
        }

        return model;
    }

    private static PlotModel BuildPie(ChartSpec spec)
    {
        var model = CreateModel(spec.Title);
        // PieSeries 不画图例，分片名直接写在扇区里（"运行 70%"）
        model.IsLegendVisible = false;
        model.Legends.Clear();

        var series = new PieSeries
        {
            StrokeThickness = 1,
            Stroke = ChartPalette.Border,
            Diameter = 0.86,
            InnerDiameter = 0,
            StartAngle = -90,
            // 占位符：{0}=数值、{1}=分片名、{2}=百分比
            InsideLabelFormat = "{1} {2:0.#}%",
            OutsideLabelFormat = null,
            TickRadialLength = 0,
            TickHorizontalLength = 0,
            TickLabelDistance = 0,
            InsideLabelColor = OxyColors.White,
            FontSize = 11,
        };
        var values = spec.Series[0].Values;
        for (var i = 0; i < spec.Labels.Count; i++)
        {
            var slice = new PieSlice(spec.Labels[i], values[i])
            {
                Fill = SeriesColors[i % SeriesColors.Length],
            };
            series.Slices.Add(slice);
        }

        model.Series.Add(series);
        return model;
    }
}
