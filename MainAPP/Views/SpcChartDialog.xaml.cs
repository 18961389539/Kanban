using System.Windows;
using Kanban.Contracts.Dtos;
using MainAPP.Resources;
using MainAPP.Services;
using OxyPlot;

namespace MainAPP.Views;

/// <summary>SPC I-MR 控制图只读对话框：展示单值图、移动极差图与 Nelson 判异点列表。</summary>
public partial class SpcChartDialog : Window
{
    public string HeaderText { get; } = "";
    public string SummaryText { get; } = "";
    public string ViolationsText { get; } = "";
    public PlotModel? IChartModel { get; }
    public PlotModel? MrChartModel { get; }

    public SpcChartDialog(QualitySpcChartResponse data)
    {
        InitializeComponent();

        HeaderText = $"{Strings.Qm_SpcChart} · {data.DeviceName} / {data.ItemName}";
        SummaryText = string.Join("   ",
            $"{Strings.Qm_SpcSampleCount}: {data.SampleCount}",
            $"{Strings.Qm_SpcCenterLine}: {data.CenterLine:0.###}",
            $"UCL: {data.UpperControlLimit:0.###}",
            $"LCL: {data.LowerControlLimit:0.###}",
            $"{Strings.Qm_SpcMovingRange}: {data.MovingRangeAverage:0.###}",
            $"{Strings.Qm_SpcMrUpperLimit}: {data.MovingRangeUpperControlLimit:0.###}");
        ViolationsText = BuildViolationsText(data);
        IChartModel = ChartService.BuildSpcIndividualsChart(data);
        MrChartModel = ChartService.BuildSpcMovingRangeChart(data);
        DataContext = this;
    }

    internal static string BuildViolationsText(QualitySpcChartResponse data)
    {
        if (data.Violations.Count == 0)
            return Strings.Qm_SpcNoViolations;

        var valueByIndex = data.Points.ToDictionary(p => p.Index, p => p.Value);
        var lines = data.Violations.Select(v =>
        {
            var value = valueByIndex.TryGetValue(v.Index, out var raw) ? raw : double.NaN;
            return string.Format(
                Strings.Qm_SpcViolationFormat,
                v.Index + 1,
                RuleText(v.Rule),
                double.IsFinite(value) ? value.ToString("0.####") : "—");
        });
        return string.Join(Environment.NewLine, lines);
    }

    private static string RuleText(int rule) => rule switch
    {
        1 => Strings.Qm_SpcRule1,
        2 => Strings.Qm_SpcRule2,
        3 => Strings.Qm_SpcRule3,
        4 => Strings.Qm_SpcRule4,
        _ => rule.ToString(),
    };

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
