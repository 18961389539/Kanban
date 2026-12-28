using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanban.Collector.Core.Data;
using MainAPP.Resources;
using MainAPP.Services;

namespace MainAPP.ViewModels;

/// <summary>故障诊断页的报警时间轴条目。</summary>
public sealed class AssistantDiagnosisTimelineView
{
    public string TimeText { get; init; } = "";
    public string Label { get; init; } = "";
    public string Detail { get; init; } = "";
    public bool IsFirstOut { get; init; }
    public string KindKey { get; init; } = "";
    public string FirstOutTag => IsFirstOut ? AssistantUiVocabulary.DiagnosisFirstOut : "";
    public bool HasFirstOutTag => IsFirstOut;
}

/// <summary>故障诊断页的候选根因条目（带证据与建议排查项）。</summary>
public sealed class AssistantDiagnosisCauseView
{
    public string Name { get; init; } = "";
    public string StatusText { get; init; } = "";
    public bool IsConfirmed { get; init; }
    public string ConfidenceText { get; init; } = "";
    public string SourceText { get; init; } = "";
    public IReadOnlyList<string> Evidence { get; init; } = [];
    public IReadOnlyList<string> Checks { get; init; } = [];
    public bool HasEvidence => Evidence.Count > 0;
    public bool HasChecks => Checks.Count > 0;
    public string StatusKey => IsConfirmed ? "Confirmed" : "Suspected";
}

/// <summary>
/// 故障诊断页签：选择设备与时间范围后调用根因分析，展示结论、首发报警、
/// 报警时间轴与带证据的候选原因，支持导出诊断报告。
/// </summary>
public partial class AssistantDiagnosisViewModel : ObservableObject
{
    private readonly RootCauseAnalyzer? _analyzer;
    private readonly DeviceRepository? _devices;
    private readonly FaultExperienceService? _faultExperience;
    private readonly Func<DateTime> _clock;
    private readonly Func<DateTime, string?, string?, DiagnosisReport>? _analyzeOverride;
    private readonly string? _exportDirectory;
    private DiagnosisReport? _report;

    public AssistantDiagnosisViewModel(
        RootCauseAnalyzer? analyzer = null,
        DeviceRepository? devices = null,
        Func<DateTime>? clock = null,
        Func<DateTime, string?, string?, DiagnosisReport>? analyzeOverride = null,
        string? exportDirectory = null,
        FaultExperienceService? faultExperience = null)
    {
        _analyzer = analyzer;
        _devices = devices;
        _faultExperience = faultExperience;
        _clock = clock ?? (() => DateTime.Now);
        _analyzeOverride = analyzeOverride;
        _exportDirectory = exportDirectory;
        DeviceOptions = new ObservableCollection<string> { AssistantUiVocabulary.DiagnosisAllDevices };
        PeriodOptions = new ObservableCollection<string>(
        [
            AssistantUiVocabulary.DiagnosisPeriodName(0),
            AssistantUiVocabulary.DiagnosisPeriodName(1),
            AssistantUiVocabulary.DiagnosisPeriodName(2),
            AssistantUiVocabulary.DiagnosisPeriodName(3),
        ]);
        _selectedDeviceOption = AssistantUiVocabulary.DiagnosisAllDevices;
        RefreshDevices();
    }

    public ObservableCollection<string> DeviceOptions { get; }

    public ObservableCollection<string> PeriodOptions { get; }

    public ObservableCollection<AssistantDiagnosisTimelineView> Timeline { get; } = [];

    public ObservableCollection<AssistantDiagnosisCauseView> Causes { get; } = [];

    public ObservableCollection<string> RelatedFaultCases { get; } = [];

    [ObservableProperty]
    private string _selectedDeviceOption = "";

    [ObservableProperty]
    private int _selectedPeriodIndex;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasReport;

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private string _conclusionText = "";

    [ObservableProperty]
    private string _conclusionKey = "";

    [ObservableProperty]
    private string _summaryText = "";

    [ObservableProperty]
    private string _deviceText = "";

    [ObservableProperty]
    private string _periodText = "";

    [ObservableProperty]
    private string _generatedAtText = "";

    [ObservableProperty]
    private string _firstOutText = "";

    [ObservableProperty]
    private bool _hasFirstOut;

    [ObservableProperty]
    private bool _hasIncident;

    [ObservableProperty]
    private string _alarmCountText = "";

    [ObservableProperty]
    private bool _hasConfirmedCause;

    public bool ShowEmpty => !HasReport && !IsBusy && !HasError;

    public bool HasError => StatusText.Length > 0 && !HasReport;

    public bool HasTimeline => Timeline.Count > 0;

    public bool HasCauses => Causes.Count > 0;

    public bool CanRun => !IsBusy;

    public void Refresh()
    {
        RefreshDevices();
    }

    private void RefreshDevices()
    {
        var current = SelectedDeviceOption;
        DeviceOptions.Clear();
        DeviceOptions.Add(AssistantUiVocabulary.DiagnosisAllDevices);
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
                // 设备列表读取失败时保留“全部设备”，不阻断诊断页打开。
            }
        }

        SelectedDeviceOption = DeviceOptions.Contains(current) ? current : AssistantUiVocabulary.DiagnosisAllDevices;
    }

    [RelayCommand(CanExecute = nameof(CanRunDiagnosis))]
    private async Task RunAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        StatusText = AssistantUiVocabulary.DiagnosisLoading;
        ClearReport();
        NotifyState();
        try
        {
            var now = _clock();
            var all = AssistantUiVocabulary.DiagnosisAllDevices;
            var device = SelectedDeviceOption == all || string.IsNullOrWhiteSpace(SelectedDeviceOption)
                ? ""
                : SelectedDeviceOption.Trim();
            var period = AssistantUiVocabulary.DiagnosisPeriodQuery(SelectedPeriodIndex);
            DiagnosisReport? report;
            if (_analyzeOverride != null)
            {
                report = _analyzeOverride(now, device, period);
            }
            else if (_analyzer != null)
            {
                report = await Task.Run(() => _analyzer.Analyze(now, device, period, device)).ConfigureAwait(true);
            }
            else
            {
                StatusText = AssistantUiVocabulary.DiagnosisUnavailable;
                return;
            }

            if (report == null)
            {
                StatusText = AssistantUiVocabulary.DiagnosisUnavailable;
                return;
            }

            Apply(report);
            RelatedFaultCases.Clear();
            if (_faultExperience != null && report.Incident != null)
            {
                foreach (var match in _faultExperience.FindSimilarForDiagnosis(report).Take(5))
                {
                    var cause = string.IsNullOrWhiteSpace(match.Case.ActualCause)
                        ? match.Case.AiSuggestedCause
                        : match.Case.ActualCause;
                    RelatedFaultCases.Add($"{match.Case.CaseId}（相似度 {match.Similarity:P0}）：{cause}");
                }
            }
            StatusText = "";
        }
        catch (Exception ex)
        {
            StatusText = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.DiagnosisFailed, ex.Message);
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
        if (_report == null)
            return;
        try
        {
            var now = _clock();
            var directory = _exportDirectory ?? AssistantReportExporter.DefaultDirectory();
            var path = AssistantReportExporter.WriteText(directory, "diagnosis", BuildMarkdown(_report), now);
            StatusText = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.DiagnosisExportSucceeded, path);
        }
        catch (Exception ex)
        {
            StatusText = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.DiagnosisExportFailed, ex.Message);
        }

        NotifyState();
    }

    [RelayCommand(CanExecute = nameof(CanSaveFaultCase))]
    private void SaveAsFaultCase(AssistantDiagnosisCauseView? cause)
    {
        if (_report == null || _faultExperience == null)
            return;
        var saved = _faultExperience.SaveFromDiagnosis(
            _report,
            cause?.Name ?? _report.Candidates.FirstOrDefault()?.Name,
            cause is { Checks.Count: > 0 } ? string.Join("；", cause.Checks) : null,
            _clock());
        if (saved != null)
            StatusText = $"已沉淀为故障经验案例：{saved.CaseId}";
    }

    private bool CanSaveFaultCase(AssistantDiagnosisCauseView? _)
        => !IsBusy && _report?.Incident != null && _faultExperience != null;

    private void Apply(DiagnosisReport report)
    {
        _report = report;
        ConclusionText = report.ConclusionText;
        ConclusionKey = report.Conclusion.ToString();
        SummaryText = report.Summary;
        DeviceText = string.IsNullOrWhiteSpace(report.DeviceName)
            ? AssistantUiVocabulary.DiagnosisAllDevices
            : report.DeviceName.Trim();
        PeriodText = AssistantUiVocabulary.DiagnosisPeriodName(SelectedPeriodIndex);
        GeneratedAtText = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.DiagnosisGeneratedAtFormat, report.GeneratedAt);
        FirstOutText = report.FirstOutAlarmName ?? "";
        HasFirstOut = !string.IsNullOrWhiteSpace(FirstOutText);
        HasIncident = report.Incident != null;
        AlarmCountText = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.DiagnosisAlarmCountFormat, report.Incident?.AlarmCount ?? 0);
        HasConfirmedCause = report.HasConfirmedCause;

        Timeline.Clear();
        foreach (var item in report.Timeline)
        {
            Timeline.Add(new AssistantDiagnosisTimelineView
            {
                TimeText = item.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                Label = item.Label,
                Detail = item.Detail,
                IsFirstOut = item.IsFirstOut,
                KindKey = item.Kind.ToString(),
            });
        }

        Causes.Clear();
        foreach (var candidate in report.Candidates)
        {
            var confidence = candidate.Confidence <= 1 ? candidate.Confidence * 100 : candidate.Confidence;
            Causes.Add(new AssistantDiagnosisCauseView
            {
                Name = candidate.Name,
                StatusText = AssistantDiagnosisVocabulary.CauseStatusName(candidate.Status),
                IsConfirmed = candidate.IsConfirmed,
                ConfidenceText = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.DiagnosisConfidenceFormat, confidence),
                SourceText = AssistantUiVocabulary.DiagnosisSource(candidate.Source),
                Evidence = candidate.Evidence.Select(item => item.Description).Where(text => !string.IsNullOrWhiteSpace(text)).ToList(),
                Checks = candidate.RecommendedChecks.Where(text => !string.IsNullOrWhiteSpace(text)).ToList(),
            });
        }

        HasReport = true;
        OnPropertyChanged(nameof(HasTimeline));
        OnPropertyChanged(nameof(HasCauses));
        NotifyState();
    }

    private void ClearReport()
    {
        _report = null;
        HasReport = false;
        ConclusionText = "";
        ConclusionKey = "";
        SummaryText = "";
        DeviceText = "";
        PeriodText = "";
        GeneratedAtText = "";
        FirstOutText = "";
        HasFirstOut = false;
        HasIncident = false;
        AlarmCountText = "";
        HasConfirmedCause = false;
        Timeline.Clear();
        Causes.Clear();
        OnPropertyChanged(nameof(HasTimeline));
        OnPropertyChanged(nameof(HasCauses));
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(CanRun));
        RunCommand.NotifyCanExecuteChanged();
        SaveAsFaultCaseCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
    }

    private bool CanRunDiagnosis() => !IsBusy;

    private bool CanExport() => _report != null;

    partial void OnIsBusyChanged(bool value) => NotifyState();

    partial void OnHasReportChanged(bool value) => NotifyState();

    partial void OnStatusTextChanged(string value) => NotifyState();

    private static string BuildMarkdown(DiagnosisReport report)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# " + AssistantUiVocabulary.DiagnosisExportTitle);
        builder.AppendLine(string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.DiagnosisGeneratedAtFormat, report.GeneratedAt));
        builder.AppendLine(string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.ReportHeaderDevice, report.DeviceName));
        builder.AppendLine();
        builder.AppendLine("## " + AssistantUiVocabulary.DiagnosisCausesTitle);
        builder.AppendLine(report.ConclusionText);
        if (!string.IsNullOrWhiteSpace(report.Summary) && !string.Equals(report.Summary, report.ConclusionText, StringComparison.Ordinal))
            builder.AppendLine(report.Summary);
        if (!string.IsNullOrWhiteSpace(report.FirstOutAlarmName))
            builder.AppendLine(AssistantUiVocabulary.DiagnosisFirstOut + ": " + report.FirstOutAlarmName);
        builder.AppendLine();

        builder.AppendLine("## " + AssistantUiVocabulary.DiagnosisTimelineTitle);
        if (report.Timeline.Count == 0)
        {
            builder.AppendLine(AssistantUiVocabulary.DiagnosisNoTimeline);
        }
        else
        {
            foreach (var item in report.Timeline)
            {
                var marker = item.IsFirstOut ? "[" + AssistantUiVocabulary.DiagnosisFirstOut + "] " : "";
                builder.AppendLine("- " + item.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + marker + item.Label + ": " + item.Detail);
            }
        }

        builder.AppendLine();
        builder.AppendLine("## " + AssistantUiVocabulary.DiagnosisCausesTitle);
        foreach (var candidate in report.Candidates)
        {
            var confidence = candidate.Confidence <= 1 ? candidate.Confidence * 100 : candidate.Confidence;
            builder.AppendLine("### " + candidate.Name + " (" + AssistantDiagnosisVocabulary.CauseStatusName(candidate.Status) + ", "
                + string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.DiagnosisConfidenceFormat, confidence) + ")");
            if (candidate.Evidence.Count > 0)
            {
                builder.AppendLine(AssistantUiVocabulary.DiagnosisEvidenceTitle + ":");
                foreach (var evidence in candidate.Evidence)
                    builder.AppendLine("- " + evidence.Description);
            }

            if (candidate.RecommendedChecks.Count > 0)
            {
                builder.AppendLine(AssistantUiVocabulary.DiagnosisChecksTitle + ":");
                foreach (var check in candidate.RecommendedChecks)
                    builder.AppendLine("- " + check);
            }
        }

        builder.AppendLine();
        builder.AppendLine(AssistantUiVocabulary.ReportFooter);
        return builder.ToString().TrimEnd();
    }
}
