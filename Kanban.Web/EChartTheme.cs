namespace Kanban.Web;

/// <summary>
/// Web 端 ECharts 深色主题的单一来源。
///
/// 背景：此前 Review / Monitoring / HistoryQuery.* 各自重复手写 tooltip、axisLabel、
/// axisLine、valueAxis、grid、legend 的配色，色值以十六进制字面量散落在各处
/// （#212834 / #8B92A0 / #2A323F / #E5E7EB / #9CA3AF）。改主题时要逐文件找，
/// 且各页的 grid 边距自由取值，导致同一套"深色图表"在不同页有细微差异。
///
/// 本类把颜色与常用片段收敛为单源；语义色（跑绿/报警红/良率紫等）继续走
/// <see cref="UiPalette"/>，避免两套色板。
/// </summary>
public static class EChartTheme
{
    // ─── 图表主题色（与 app.css 的 :root 变量同值） ───
    /// <summary>卡片底 / 轴线内的分隔线（--card）。</summary>
    public const string Card = "#212834";
    /// <summary>轴线、tooltip 边框、dataZoom 边框（--border）。</summary>
    public const string Border = "#2A323F";
    /// <summary>轴标签、次要文字（--text-3）。</summary>
    public const string AxisLabelColor = "#8B92A0";
    /// <summary>正文文字、tooltip 文字（--text）。</summary>
    public const string TextColor = "#E5E7EB";
    /// <summary>图例文字（--text-2 / --gray）。</summary>
    public const string LegendColor = "#9CA3AF";
    /// <summary>轴标签之外的次要文字：数据标签、堆叠标签等（与 LegendColor 同值，语义区分）。</summary>
    public const string MutedTextColor = "#9CA3AF";

    // ─── 标准 grid 边距（消灭各页自由取值） ───
    /// <summary>柱状/折线图：左侧留给 Y 轴标签，底部留给 X 轴标签。</summary>
    public static Dictionary<string, object?> GridBar() => new()
    {
        ["left"] = 48,
        ["right"] = 16,
        ["top"] = 24,
        ["bottom"] = 28,
        ["containLabel"] = true,
    };

    /// <summary>带 dataZoom 滑块的图：底部需额外留出滑块高度。</summary>
    public static Dictionary<string, object?> GridWithZoom() => new()
    {
        ["left"] = 48,
        ["right"] = 16,
        ["top"] = 24,
        ["bottom"] = 56,
        ["containLabel"] = true,
    };

    /// <summary>甘特/横向时间条：轴标签在内部，边距更紧。</summary>
    public static Dictionary<string, object?> GridGantt() => new()
    {
        ["left"] = 16,
        ["right"] = 24,
        ["top"] = 24,
        ["bottom"] = 24,
        ["containLabel"] = true,
    };

    // ─── 常用片段 ───

    /// <summary>坐标轴触发的 tooltip（深色底 + 边框 + 正文色）。</summary>
    public static Dictionary<string, object?> TooltipAxis() => new()
    {
        ["trigger"] = "axis",
        ["backgroundColor"] = Card,
        ["borderColor"] = Border,
        ["textStyle"] = new Dictionary<string, object?> { ["color"] = TextColor },
    };

    /// <summary>图表项触发的 tooltip（饼图/散点等）。</summary>
    public static Dictionary<string, object?> TooltipItem() => new()
    {
        ["trigger"] = "item",
        ["backgroundColor"] = Card,
        ["borderColor"] = Border,
        ["textStyle"] = new Dictionary<string, object?> { ["color"] = TextColor },
    };

    /// <summary>坐标轴标签（轴标签色 + 自动隐藏重叠）。</summary>
    public static Dictionary<string, object?> AxisLabel(bool hideOverlap = true) => new()
    {
        ["color"] = AxisLabelColor,
        ["hideOverlap"] = hideOverlap,
    };

    /// <summary>坐标轴线（仅描边色）。</summary>
    public static Dictionary<string, object?> AxisLine() => new()
    {
        ["lineStyle"] = new Dictionary<string, object?> { ["color"] = Border },
    };

    /// <summary>数值轴（标签色 + 卡片色分隔线）。</summary>
    public static Dictionary<string, object?> ValueAxis() => new()
    {
        ["type"] = "value",
        ["axisLabel"] = new Dictionary<string, object?> { ["color"] = AxisLabelColor },
        ["splitLine"] = new Dictionary<string, object?> { ["lineStyle"] = new Dictionary<string, object?> { ["color"] = Card } },
    };

    /// <summary>滚动/缩放条（内置滚轮 + 底部滑块）。</summary>
    public static object[] DataZoom() =>
    [
        new Dictionary<string, object?> { ["type"] = "inside" },
        new Dictionary<string, object?> { ["type"] = "slider", ["height"] = 14, ["bottom"] = 6, ["borderColor"] = Border },
    ];

    /// <summary>图例（图例文字色）。</summary>
    public static Dictionary<string, object?> Legend(string[] data) => new()
    {
        ["data"] = data,
        ["textStyle"] = new Dictionary<string, object?> { ["color"] = LegendColor },
    };
}
