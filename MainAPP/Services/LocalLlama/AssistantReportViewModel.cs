using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Services;
using MainAPP.Resources;
using MainAPP.Services;

namespace MainAPP.ViewModels;

/// <summary>分析报告页：按日报/周报/交接班口径本地生成报告，可导出 Markdown 并查看历史导出记录。</summary>
public partial class AssistantReportViewModel : ObservableObject
{
    private readonly AssistantReportService? _reports;
    private readonly DeviceRepository? _devices;
    private readonly Func<DateTime> _clock;
    private readonly string _exportDirectory;

    public AssistantReportViewModel(
        AssistantReportService? reports = null,
        DeviceRepository? devices = null,
        Func<DateTime>? clock = null,
        string? exportDirectory = null)
    {
        _reports = reports;
        _devices = devices;
        _clock = clock ?? (() => DateTime.Now);
        _exportDirectory = exportDirectory ?? AssistantReportExporter.DefaultDirectory();
        KindOptions = new ObservableCollection<string>(
        [
            AssistantUiVocabulary.ReportKindName(AssistantReportKind.Daily),
            AssistantUiVocabulary.ReportKindName(AssistantReportKind.Weekly),
            AssistantUiVocabulary.ReportKindName(AssistantReportKind.Handover),
        ]);
        DeviceOptions = new ObservableCollection<string> { AssistantUiVocabulary.ReportAllDevices };
        _selectedDeviceOption = AssistantUiVocabulary.ReportAllDevices;
        RefreshDevices();
        RefreshSaved();
    }

    public ObservableCollection<string> KindOptions { get; }

    public ObservableCollection<string> DeviceOptions { get; }

    public ObservableCollection<string> SavedReports { get; } = [];

    [ObservableProperty]
    private int _selectedKindIndex;

    [ObservableProperty]
    private string _selectedDeviceOption = "";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _markdownText = "";

    [ObservableProperty]
    private string _savedCountText = "";

    private AssistantReport? _current;

    public bool HasReport => _current != null;

    public bool HasError => StatusText.Length > 0 && !HasReport;

    public bool ShowEmpty => !HasReport && !IsBusy && !HasError;

    public bool CanGenerate => !IsBusy && _reports != null;

    public bool CanExport => !IsBusy && _current != null;

    public bool HasSavedReports => SavedReports.Count > 0;

    public void Refresh()
    {
        RefreshDevices();
        RefreshSaved();
    }

    private void RefreshDevices()
    {
        var current = SelectedDeviceOption;
        DeviceOptions.Clear();
        DeviceOptions.Add(AssistantUiVocabulary.ReportAllDevices);
        if (_devices != null)
        {
            try
            {
                foreach (var device in _devices.GetDevicesSnapshot())
                {
                    var name = device.Name?.Trim();
                    if (!string.IsNullOrWhiteSpace(name) && !DeviceOptions.Contains(name))
                        DeviceOptions.Add(name!);
                }
            }
            catch (Exception)
            {
                // 设备列表读取失败时保留“全部设备”，不阻断报告生成。
            }
        }

        SelectedDeviceOption = DeviceOptions.Contains(current) ? current : AssistantUiVocabulary.ReportAllDevices;
    }

    [RelayCommand(CanExecute = nameof(CanGenerate))]
    private async Task GenerateAsync()
    {
        if (_reports == null || IsBusy)
            return;
        IsBusy = true;
        StatusText = AssistantUiVocabulary.ReportGenerating;
        NotifyState();
        try
        {
            var kind = (AssistantReportKind)Math.Clamp(SelectedKindIndex, 0, 2);
            var device = SelectedDeviceOption == AssistantUiVocabulary.ReportAllDevices
                ? ""
                : (SelectedDeviceOption ?? "").Trim();
            var report = await Task.Run(() => _reports.Generate(kind, _clock(), device)).ConfigureAwait(true);
            _current = report;
            Title = report.Title;
            MarkdownText = report.Content;
            StatusText = "";
            RefreshSaved();
        }
        catch (Exception ex)
        {
            StatusText = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ReportFailed, ex.Message);
        }
        finally
        {
            IsBusy = false;
            NotifyState();
        }
    }

    [RelayCommand(CanExecute = nameof(CanExport))]
    private void Export()
    {
        if (_current == null)
            return;
        try
        {
            var path = AssistantReportExporter.ExportReport(_current, _exportDirectory);
            StatusText = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ReportExportSucceeded, path);
            RefreshSaved();
        }
        catch (Exception ex)
        {
            StatusText = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ReportExportFailed, ex.Message);
        }

        NotifyState();
    }

    [RelayCommand]
    public void RefreshSaved()
    {
        SavedReports.Clear();
        try
        {
            if (Directory.Exists(_exportDirectory))
            {
                foreach (var file in Directory.EnumerateFiles(_exportDirectory, "*.md")
                    .OrderByDescending(File.GetLastWriteTime)
                    .Take(50))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    var stamp = File.GetLastWriteTime(file);
                    SavedReports.Add(string.Format(CultureInfo.InvariantCulture,
                        AssistantUiVocabulary.ReportSavedItemFormat,
                        name,
                        string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ReportSavedAtFormat, stamp)));
                }
            }
        }
        catch (IOException)
        {
            // 导出目录不可读时保留空列表，不阻断报告生成。
        }
        catch (UnauthorizedAccessException)
        {
            // 同上。
        }

        SavedCountText = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ReportSavedCountFormat, SavedReports.Count);
        OnPropertyChanged(nameof(HasSavedReports));
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(HasReport));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(CanGenerate));
        OnPropertyChanged(nameof(CanExport));
        GenerateCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsBusyChanged(bool value) => NotifyState();

    partial void OnStatusTextChanged(string value) => NotifyState();
}
