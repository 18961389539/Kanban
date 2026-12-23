using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MainAPP.Helpers;
using MainAPP.Resources;
using MainAPP.Services;

namespace MainAPP.ViewModels;

/// <summary>交接班报告指标对比行（供界面表格绑定）。</summary>
public sealed class ShiftReportMetricRow
{
    public string Metric { get; init; } = "";
    public string Current { get; init; } = "";
    public string Previous { get; init; } = "";
    public string Change { get; init; } = "";
    public bool IsWorse { get; init; }
}

/// <summary>
/// 交接班报告页面 ViewModel：展示最新正式报告、历史报告列表、指标对比与本地导出。
/// </summary>
public sealed partial class ShiftReportViewModel : ObservableObject, IDisposable
{
    private readonly AssistantReportRepository _repository;
    private readonly AssistantReportScheduler _scheduler;
    private bool _disposed;

    public ShiftReportViewModel(
        AssistantReportRepository repository,
        AssistantReportScheduler scheduler)
    {
        _repository = repository;
        _scheduler = scheduler;
        _scheduler.ReportGenerated += OnReportGenerated;
        Load();
    }

    public ObservableCollection<AssistantShiftReport> Reports { get; } = [];

    public ObservableCollection<ShiftReportMetricRow> MetricRows { get; } = [];

    [ObservableProperty]
    private AssistantReportType _selectedType = AssistantReportType.Shift;

    [ObservableProperty]
    private AssistantShiftReport? _selectedReport;

    [ObservableProperty]
    private string _reportContent = AssistantShiftReportVocabulary.UiEmptyContent;

    [ObservableProperty]
    private string _statusText = "";

    public string NoReportsText => AssistantShiftReportVocabulary.UiNoReports;

    public string SubtitleText => AssistantShiftReportVocabulary.UiSubtitle;

    public string ColumnTitle => AssistantShiftReportVocabulary.UiColumnTitle;
    public string ColumnPeriod => AssistantShiftReportVocabulary.UiColumnPeriod;
    public string ColumnGenerated => AssistantShiftReportVocabulary.UiColumnGenerated;
    public string ColumnSource => AssistantShiftReportVocabulary.UiColumnSource;
    public string ColumnShift => AssistantShiftReportVocabulary.UiColumnShift;
    public string ButtonRefresh => AssistantShiftReportVocabulary.UiRefresh;
    public string ButtonExportMd => AssistantShiftReportVocabulary.UiExportMd;
    public string ButtonExportTxt => AssistantShiftReportVocabulary.UiExportTxt;
    public string ButtonExportCsv => AssistantShiftReportVocabulary.UiExportCsv;
    public string HeaderMetric => AssistantShiftReportVocabulary.UiColumnMetric;
    public string HeaderCurrent => AssistantShiftReportVocabulary.UiColumnCurrent;
    public string HeaderPrevious => AssistantShiftReportVocabulary.UiColumnPrevious;
    public string HeaderChange => AssistantShiftReportVocabulary.UiColumnChange;

    partial void OnSelectedTypeChanged(AssistantReportType value) => Load();

    partial void OnSelectedReportChanged(AssistantShiftReport? value)
    {
        MetricRows.Clear();
        if (value is null)
        {
            ReportContent = AssistantShiftReportVocabulary.UiEmptyContent;
            return;
        }
        ReportContent = value.Content;
        var cur = value.Metrics;
        var prev = value.PreviousMetrics;
        void Add(string metric, double currentValue, double? previousValue)
        {
            MetricRows.Add(new ShiftReportMetricRow
            {
                Metric = metric,
                Current = AssistantShiftReportVocabulary.FormatMetricValue(metric, currentValue),
                Previous = previousValue is null
                    ? AssistantShiftReportVocabulary.DeltaNone
                    : AssistantShiftReportVocabulary.FormatMetricValue(metric, previousValue.Value),
                Change = AssistantShiftReportVocabulary.FormatDelta(metric, currentValue, previousValue),
                IsWorse = AssistantShiftReportVocabulary.IsWorse(metric, currentValue, previousValue),
            });
        }
        Add(AssistantShiftReportVocabulary.MetricOutput, cur.Output, prev?.Output);
        Add(AssistantShiftReportVocabulary.MetricPassRate, cur.PassRate, prev?.PassRate);
        Add(AssistantShiftReportVocabulary.MetricOee, cur.Oee, prev?.Oee);
        Add(AssistantShiftReportVocabulary.MetricDowntime, cur.DowntimeMinutes, prev?.DowntimeMinutes);
        Add(AssistantShiftReportVocabulary.MetricAlarmCount, cur.AlarmCount, prev?.AlarmCount);
    }

    [RelayCommand]
    public void Load()
    {
        var previousKey = SelectedReport?.Key;
        var items = _repository.List(SelectedType, limit: 100);
        UiDispatcher.Dispatch(() =>
        {
            Reports.Clear();
            foreach (var item in items)
                Reports.Add(item);
            SelectedReport = Reports.FirstOrDefault(item => item.Key == previousKey) ?? Reports.FirstOrDefault();
        });
    }

    [RelayCommand]
    public void Export(string? format)
    {
        if (SelectedReport is null)
            return;
        try
        {
            var path = _repository.Export(SelectedReport, format ?? "md");
            StatusText = string.Format(CultureInfo.CurrentCulture,
                AssistantShiftReportVocabulary.UiExportDone, path);
        }
        catch (Exception ex)
        {
            StatusText = string.Format(CultureInfo.CurrentCulture,
                AssistantShiftReportVocabulary.UiExportFailed, ex.Message);
        }
    }

    private void OnReportGenerated(AssistantShiftReport _)
    {
        if (_disposed)
            return;
        UiDispatcher.Dispatch(Load);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _scheduler.ReportGenerated -= OnReportGenerated;
    }
}
