using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanban.Collector.Core.Data;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using MainAPP.Models;
using MainAPP.Resources;
using MainAPP.Services;

namespace MainAPP.ViewModels;

/// <summary>质量检验单列表行（DTO + 本地化文案 + 语义色，避免 XAML 里堆转换器）。</summary>
public sealed class QualityInspectionRow
{
    public QualityInspectionDto Dto { get; init; } = null!;

    public string InspectionNo => Dto.InspectionNo;
    public string TypeText => QualityDisplay.TypeText(Dto.Type);
    public string DeviceName => Dto.DeviceName;
    public string ProductCode => string.IsNullOrWhiteSpace(Dto.ProductCode) ? "—" : Dto.ProductCode;
    public string BatchSnText => QualityDisplay.BatchSnText(Dto.BatchNo, Dto.Sn);
    public string Inspector => string.IsNullOrWhiteSpace(Dto.Inspector) ? "—" : Dto.Inspector;
    public int SampleSize => Dto.SampleSize;
    public string ResultText => QualityDisplay.ResultText(Dto.Result);
    public Brush ResultBrush => QualityDisplay.ResultBrush(Dto.Result);
    public string StatusText => QualityDisplay.InspectionStatusText(Dto.Status);
    public Brush StatusBrush => QualityDisplay.InspectionStatusBrush(Dto.Status);
    public string CreatedAtText => Dto.CreatedAt.ToString("yyyy-MM-dd HH:mm");
    public string RemarkText => string.IsNullOrWhiteSpace(Dto.Remark) ? "—" : Dto.Remark!;
    public IReadOnlyList<QualityItemDisplay> Items { get; init; } = [];
}

/// <summary>检验项明细展示行。</summary>
public sealed class QualityItemDisplay
{
    public string ItemName { get; init; } = "";
    public string Unit { get; init; } = "";
    public string NominalText { get; init; } = "—";
    public string LowerText { get; init; } = "—";
    public string UpperText { get; init; } = "—";
    public string MeasurementsText { get; init; } = "—";
    public string ResultText { get; init; } = "";
    public Brush ResultBrush { get; init; } = Brushes.Gray;
    public string RemarkText { get; init; } = "";
}

/// <summary>不良处置单列表行。</summary>
public sealed class NonconformanceRow
{
    public NonconformanceDto Dto { get; init; } = null!;

    public string NcrNo => Dto.NcrNo;
    public string DeviceName => Dto.DeviceName;
    public string DefectName => Dto.DefectName;
    public string BatchSnText => QualityDisplay.BatchSnText(Dto.BatchNo, Dto.Sn);
    public string SeverityText => QualityDisplay.SeverityText(Dto.Severity);
    public Brush SeverityBrush => QualityDisplay.SeverityBrush(Dto.Severity);
    public int Qty => Dto.Qty;
    public string DispositionText => QualityDisplay.DispositionText(Dto.Disposition);
    public string StatusText => QualityDisplay.NcrStatusText(Dto.Status);
    public Brush StatusBrush => QualityDisplay.NcrStatusBrush(Dto.Status);
    public string OwnerText => string.IsNullOrWhiteSpace(Dto.Owner) ? "—" : Dto.Owner!;
    public string CreatedAtText => Dto.CreatedAt.ToString("yyyy-MM-dd HH:mm");
    public string DescriptionText => string.IsNullOrWhiteSpace(Dto.Description) ? "—" : Dto.Description!;
    public string RootCauseText => string.IsNullOrWhiteSpace(Dto.RootCause) ? "—" : Dto.RootCause!;
    public string ActionText => string.IsNullOrWhiteSpace(Dto.Action) ? "—" : Dto.Action!;
}

/// <summary>过程能力行（格式化数值 + Cpk 语义色）。</summary>
public sealed class QualityCapabilityRow
{
    public string DeviceName { get; init; } = "";
    public string ItemDisplay { get; init; } = "";
    public int SampleCount { get; init; }
    public string MeanText { get; init; } = "—";
    public string StdDevText { get; init; } = "—";
    public string CpText { get; init; } = "—";
    public string CpkText { get; init; } = "—";
    public Brush CpkBrush { get; init; } = Brushes.Gray;
    public int OutOfSpecCount { get; init; }
    public Brush OutOfSpecBrush => OutOfSpecCount > 0 ? QualityDisplay.DangerBrush : QualityDisplay.NeutralBrush;
    public string PpmText { get; init; } = "0";
}

/// <summary>分布/排行统计行。</summary>
public sealed class QualityCountRow
{
    public string Name { get; init; } = "";
    public int Count { get; init; }
    public string CountText => Count.ToString("N0");
}

/// <summary>质量体系展示辅助：枚举 → 本地化文案 / 语义色（单源）。</summary>
public static class QualityDisplay
{
    public static readonly Brush SuccessBrush = Freeze(Color.FromRgb(52, 211, 153));
    public static readonly Brush DangerBrush = Freeze(Color.FromRgb(248, 113, 113));
    public static readonly Brush WarningBrush = Freeze(Color.FromRgb(251, 191, 36));
    public static readonly Brush NeutralBrush = Freeze(Color.FromRgb(156, 163, 175));

    private static Brush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static string TypeText(QualityInspectionType type) => type switch
    {
        QualityInspectionType.IQC => Strings.Qm_Type_IQC,
        QualityInspectionType.IPQC => Strings.Qm_Type_IPQC,
        QualityInspectionType.FQC => Strings.Qm_Type_FQC,
        QualityInspectionType.OQC => Strings.Qm_Type_OQC,
        QualityInspectionType.FirstArticle => Strings.Qm_Type_FirstArticle,
        _ => type.ToString(),
    };

    public static string ResultText(QualityInspectionResult result) => result switch
    {
        QualityInspectionResult.Pass => Strings.Qm_Result_Pass,
        QualityInspectionResult.Fail => Strings.Qm_Result_Fail,
        _ => Strings.Qm_Result_Pending,
    };

    public static Brush ResultBrush(QualityInspectionResult result) => result switch
    {
        QualityInspectionResult.Pass => SuccessBrush,
        QualityInspectionResult.Fail => DangerBrush,
        _ => WarningBrush,
    };

    public static string InspectionStatusText(QualityInspectionStatus status) => status switch
    {
        QualityInspectionStatus.Open => Strings.Qm_Status_Open,
        QualityInspectionStatus.Closed => Strings.Qm_Status_Closed,
        QualityInspectionStatus.Void => Strings.Qm_Status_Void,
        _ => status.ToString(),
    };

    public static Brush InspectionStatusBrush(QualityInspectionStatus status) => status switch
    {
        QualityInspectionStatus.Open => SuccessBrush,
        QualityInspectionStatus.Closed => NeutralBrush,
        _ => NeutralBrush,
    };

    public static string NcrStatusText(NonconformanceStatus status) => status switch
    {
        NonconformanceStatus.Open => Strings.Qm_NcrStatus_Open,
        NonconformanceStatus.InProgress => Strings.Qm_NcrStatus_InProgress,
        NonconformanceStatus.Closed => Strings.Qm_NcrStatus_Closed,
        _ => status.ToString(),
    };

    public static Brush NcrStatusBrush(NonconformanceStatus status) => status switch
    {
        NonconformanceStatus.Open => DangerBrush,
        NonconformanceStatus.InProgress => WarningBrush,
        _ => NeutralBrush,
    };

    public static string SeverityText(NonconformanceSeverity severity) => severity switch
    {
        NonconformanceSeverity.Minor => Strings.Qm_Sev_Minor,
        NonconformanceSeverity.Major => Strings.Qm_Sev_Major,
        NonconformanceSeverity.Critical => Strings.Qm_Sev_Critical,
        _ => severity.ToString(),
    };

    public static Brush SeverityBrush(NonconformanceSeverity severity) => severity switch
    {
        NonconformanceSeverity.Minor => WarningBrush,
        NonconformanceSeverity.Major => WarningBrush,
        NonconformanceSeverity.Critical => DangerBrush,
        _ => NeutralBrush,
    };

    public static string DispositionText(NonconformanceDisposition disposition) => disposition switch
    {
        NonconformanceDisposition.Rework => Strings.Qm_Disp_Rework,
        NonconformanceDisposition.Scrap => Strings.Qm_Disp_Scrap,
        NonconformanceDisposition.Concession => Strings.Qm_Disp_Concession,
        NonconformanceDisposition.Return => Strings.Qm_Disp_Return,
        _ => Strings.Qm_Disp_Pending,
    };

    public static string DispositionText(string dispositionName)
        => Enum.TryParse<NonconformanceDisposition>(dispositionName, out var disposition)
            ? DispositionText(disposition)
            : dispositionName;

    public static string BatchSnText(string? batch, string? sn)
    {
        var parts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(batch)) parts.Add(batch!);
        if (!string.IsNullOrWhiteSpace(sn)) parts.Add(sn!);
        return parts.Count == 0 ? "—" : string.Join(" / ", parts);
    }

    public static string Number(double? value, string format)
        => value.HasValue ? value.Value.ToString(format, CultureInfo.InvariantCulture) : "—";

    public static string Percent(double value) => value.ToString("P1", CultureInfo.InvariantCulture);
}

/// <summary>
/// 质量体系页 ViewModel（概览 / 质量检验单 / 不良处置单三个页签）。
/// 数据访问经 <see cref="IQualityService"/> 兼容 Local 与 Remote 两种运行模式；
/// 对话框经 <see cref="IQualityDialogService"/> 注入便于测试。
/// </summary>
public partial class QualityViewModel : ObservableObject, INavigationPageLifecycle
{
    public const int PageSize = 20;

    private readonly IQualityService _service;
    private readonly IQualityDialogService _dialogs;
    private readonly DeviceRepository _deviceRepository;
    private readonly IDialogService _dialog;
    private readonly UserSession _userSession;
    private bool _loaded;

    public ObservableCollection<DeviceFilterOption> DeviceOptions { get; } = [new("", Strings.Msg_AllDevices)];
    public ObservableCollection<QualityCapabilityRow> Capabilities { get; } = [];
    public ObservableCollection<QualityCountRow> DispositionStats { get; } = [];
    public ObservableCollection<QualityCountRow> TopDefects { get; } = [];
    public ObservableCollection<QualityInspectionRow> Inspections { get; } = [];
    public ObservableCollection<QualityItemDisplay> SelectedInspectionItems { get; } = [];
    public ObservableCollection<NonconformanceRow> Nonconformances { get; } = [];

    [ObservableProperty] private string _deviceFilter = "";
    [ObservableProperty] private DateTime _fromDate = DateTime.Today.AddDays(-29);
    [ObservableProperty] private DateTime _toDate = DateTime.Today;
    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private bool _isLoading;

    [ObservableProperty] private QualityOverviewDto? _overview;
    [ObservableProperty] private string _overviewRangeText = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditInspectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseInspectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteInspectionCommand))]
    private QualityInspectionRow? _selectedInspection;

    [ObservableProperty] private int _inspectionPage = 1;
    [ObservableProperty] private int _inspectionTotal;
    [ObservableProperty] private int _inspectionTotalPages = 1;
    [ObservableProperty] private string _inspectionSummary = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditNcrCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartNcrCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseNcrCommand))]
    private NonconformanceRow? _selectedNcr;

    [ObservableProperty] private int _ncrPage = 1;
    [ObservableProperty] private int _ncrTotal;
    [ObservableProperty] private int _ncrTotalPages = 1;
    [ObservableProperty] private string _ncrSummary = "";

    public string InspectionCountText => Overview?.InspectionCount.ToString("N0") ?? "0";
    public string FailCountText => Overview?.FailCount.ToString("N0") ?? "0";
    public string PendingCountText => Overview?.PendingCount.ToString("N0") ?? "0";
    public string OpenInspectionCountText => Overview?.OpenInspectionCount.ToString("N0") ?? "0";
    public string PassRateText => Overview is { } ov && ov.PassCount + ov.FailCount > 0
        ? QualityDisplay.Percent(ov.PassRate)
        : "—";
    public Brush PassRateBrush => Overview is { } ov && ov.PassCount + ov.FailCount > 0
        ? (ov.PassRate >= 0.98 ? QualityDisplay.SuccessBrush : ov.PassRate >= 0.95 ? QualityDisplay.WarningBrush : QualityDisplay.DangerBrush)
        : QualityDisplay.NeutralBrush;
    public string OpenNcrCountText => Overview?.OpenNonconformanceCount.ToString("N0") ?? "0";
    public string NcrTotalText => Overview?.NonconformanceCount.ToString("N0") ?? "0";
    public string NcrQtyText => Overview?.NonconformanceQty.ToString("N0") ?? "0";

    public bool CanEditInspection => SelectedInspection is not null;
    public bool HasSelectedInspection => SelectedInspection is not null;
    public bool HasSelectedNcr => SelectedNcr is not null;

    public QualityViewModel(
        IQualityService service,
        IQualityDialogService dialogs,
        DeviceRepository deviceRepository,
        IDialogService dialog,
        UserSession userSession)
    {
        _service = service;
        _dialogs = dialogs;
        _deviceRepository = deviceRepository;
        _dialog = dialog;
        _userSession = userSession;

        foreach (var device in _deviceRepository.GetDevicesSnapshot())
            DeviceOptions.Add(new DeviceFilterOption(device.Id, device.Name));
    }

    public void OnPageEnter()
    {
        if (!_loaded)
        {
            _loaded = true;
            _ = QueryAsync();
        }
        if (_isLiveSimulation) StartSimulationTimer();
    }

    public void OnPageExit()
    {
        // 离开页面暂停持续仿真，回来后按开关状态恢复
        _simTimer?.Stop();
    }

    // ──────────── 查询 ────────────

    [RelayCommand]
    private async Task QueryAsync()
    {
        InspectionPage = 1;
        NcrPage = 1;
        await LoadAllAsync();
    }

    [RelayCommand]
    private async Task ResetAsync()
    {
        DeviceFilter = "";
        FromDate = DateTime.Today.AddDays(-29);
        ToDate = DateTime.Today;
        await QueryAsync();
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAllAsync();

    private string? DeviceIdFilter => string.IsNullOrWhiteSpace(DeviceFilter) ? null : DeviceFilter;

    private DateTime FromDateTime => FromDate.Date;
    private DateTime ToDateTime => ToDate.Date.AddDays(1).AddSeconds(-1);

    private async Task LoadAllAsync()
    {
        IsLoading = true;
        try
        {
            var overviewTask = _service.GetOverviewAsync(new QualityOverviewRequest
            {
                From = FromDateTime,
                To = ToDateTime,
                DeviceId = DeviceIdFilter,
            });
            var inspectionsTask = _service.QueryInspectionsAsync(new QualityInspectionQueryRequest
            {
                From = FromDateTime,
                To = ToDateTime,
                DeviceId = DeviceIdFilter,
                Page = InspectionPage,
                PageSize = PageSize,
            });
            var ncrsTask = _service.QueryNonconformancesAsync(new NonconformanceQueryRequest
            {
                From = FromDateTime,
                To = ToDateTime,
                DeviceId = DeviceIdFilter,
                Page = NcrPage,
                PageSize = PageSize,
            });
            await Task.WhenAll(overviewTask, inspectionsTask, ncrsTask);

            ApplyOverview(overviewTask.Result);
            ApplyInspections(inspectionsTask.Result);
            ApplyNonconformances(ncrsTask.Result);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplyOverview(QualityOverviewDto overview)
    {
        Overview = overview;
        OverviewRangeText = $"{overview.From:yyyy-MM-dd HH:mm} ~ {overview.To:yyyy-MM-dd HH:mm}";
        Capabilities.Clear();
        foreach (var cap in overview.Capabilities)
        {
            var cpk = cap.Cpk;
            Capabilities.Add(new QualityCapabilityRow
            {
                DeviceName = string.IsNullOrWhiteSpace(cap.DeviceName) ? cap.DeviceId : cap.DeviceName,
                ItemDisplay = string.IsNullOrWhiteSpace(cap.Unit) ? cap.ItemName : $"{cap.ItemName} ({cap.Unit})",
                SampleCount = cap.SampleCount,
                MeanText = QualityDisplay.Number(cap.Mean, "0.###"),
                StdDevText = QualityDisplay.Number(cap.StdDev, "0.###"),
                CpText = QualityDisplay.Number(cap.Cp, "0.00"),
                CpkText = QualityDisplay.Number(cap.Cpk, "0.00"),
                CpkBrush = cpk is null
                    ? QualityDisplay.NeutralBrush
                    : cpk.Value >= 1.33
                        ? QualityDisplay.SuccessBrush
                        : cpk.Value >= 1.0
                            ? QualityDisplay.WarningBrush
                            : QualityDisplay.DangerBrush,
                OutOfSpecCount = cap.OutOfSpecCount,
                PpmText = cap.EstimatedPpm.ToString("N0"),
            });
        }

        DispositionStats.Clear();
        foreach (var stat in overview.DispositionStats)
            DispositionStats.Add(new QualityCountRow { Name = QualityDisplay.DispositionText(stat.Name), Count = stat.Count });

        TopDefects.Clear();
        foreach (var stat in overview.TopDefects)
            TopDefects.Add(new QualityCountRow { Name = stat.Name, Count = stat.Count });

        NotifyOverviewChanged();
    }

    private void NotifyOverviewChanged()
    {
        OnPropertyChanged(nameof(InspectionCountText));
        OnPropertyChanged(nameof(FailCountText));
        OnPropertyChanged(nameof(PendingCountText));
        OnPropertyChanged(nameof(OpenInspectionCountText));
        OnPropertyChanged(nameof(PassRateText));
        OnPropertyChanged(nameof(PassRateBrush));
        OnPropertyChanged(nameof(OpenNcrCountText));
        OnPropertyChanged(nameof(NcrTotalText));
        OnPropertyChanged(nameof(NcrQtyText));
    }

    private void ApplyInspections(QualityInspectionQueryResponse response)
    {
        var selectedId = SelectedInspection?.Dto.Id;
        Inspections.Clear();
        foreach (var dto in response.Items)
            Inspections.Add(ToInspectionRow(dto));
        InspectionTotal = response.Total;
        InspectionTotalPages = Math.Max(1, (int)Math.Ceiling(response.Total / (double)PageSize));
        InspectionSummary = $"{InspectionPage} / {InspectionTotalPages} · {InspectionTotal}";
        SelectedInspection = selectedId is null ? null : Inspections.FirstOrDefault(r => r.Dto.Id == selectedId);
    }

    private void ApplyNonconformances(NonconformanceQueryResponse response)
    {
        var selectedId = SelectedNcr?.Dto.Id;
        Nonconformances.Clear();
        foreach (var dto in response.Items)
            Nonconformances.Add(ToNonconformanceRow(dto));
        NcrTotal = response.Total;
        NcrTotalPages = Math.Max(1, (int)Math.Ceiling(response.Total / (double)PageSize));
        NcrSummary = $"{NcrPage} / {NcrTotalPages} · {NcrTotal}";
        SelectedNcr = selectedId is null ? null : Nonconformances.FirstOrDefault(r => r.Dto.Id == selectedId);
    }

    private static QualityInspectionRow ToInspectionRow(QualityInspectionDto dto) => new()
    {
        Dto = dto,
        Items = dto.Items.Select(item => new QualityItemDisplay
        {
            ItemName = item.ItemName,
            Unit = item.Unit,
            NominalText = QualityDisplay.Number(item.Nominal, "0.###"),
            LowerText = QualityDisplay.Number(item.LowerLimit, "0.###"),
            UpperText = QualityDisplay.Number(item.UpperLimit, "0.###"),
            MeasurementsText = item.Measurements.Count == 0
                ? "—"
                : string.Join(", ", item.Measurements.Select(v => v.ToString("0.####", CultureInfo.InvariantCulture))),
            ResultText = QualityDisplay.ResultText(item.Result),
            ResultBrush = QualityDisplay.ResultBrush(item.Result),
            RemarkText = item.Remark ?? "",
        }).ToList(),
    };

    private static NonconformanceRow ToNonconformanceRow(NonconformanceDto dto) => new() { Dto = dto };

    partial void OnSelectedInspectionChanged(QualityInspectionRow? value)
    {
        SelectedInspectionItems.Clear();
        if (value is null) return;
        foreach (var item in value.Items)
            SelectedInspectionItems.Add(item);
    }

    partial void OnSelectedNcrChanged(NonconformanceRow? value)
    {
        EditNcrCommand.NotifyCanExecuteChanged();
        StartNcrCommand.NotifyCanExecuteChanged();
        CloseNcrCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HasSelectedNcr));
    }

    // ──────────── 检验单操作 ────────────

    [RelayCommand]
    private async Task NewInspectionAsync()
    {
        var template = new QualityInspectionDto
        {
            Id = 0,
            Type = QualityInspectionType.IPQC,
            Status = QualityInspectionStatus.Open,
            Inspector = _userSession.CurrentUserDisplay,
        };
        var result = _dialogs.ShowInspectionEditor(template, GetDeviceTuples());
        if (result is null) return;
        await ExecuteAsync(async () =>
        {
            await _service.SaveInspectionAsync(result);
            _dialog.NotifySuccess(Strings.Qm_SavedInspection);
            await LoadAllAsync();
        });
    }

    [RelayCommand(CanExecute = nameof(HasSelectedInspection))]
    private async Task EditInspectionAsync()
    {
        if (SelectedInspection is not { } row) return;
        var result = _dialogs.ShowInspectionEditor(row.Dto, GetDeviceTuples());
        if (result is null) return;
        await ExecuteAsync(async () =>
        {
            await _service.SaveInspectionAsync(result);
            _dialog.NotifySuccess(Strings.Qm_SavedInspection);
            await LoadAllAsync();
        });
    }

    [RelayCommand(CanExecute = nameof(HasSelectedInspection))]
    private async Task CloseInspectionAsync()
    {
        if (SelectedInspection is not { } row) return;
        var confirm = _dialog.Show(
            string.Format(Strings.Qm_ConfirmCloseInspection, row.InspectionNo),
            Strings.Qm_CloseInspection,
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;
        await ExecuteAsync(async () =>
        {
            await _service.CloseInspectionAsync(row.Dto.Id);
            _dialog.NotifySuccess(Strings.Qm_StatusUpdated);
            await LoadAllAsync();
        });
    }

    [RelayCommand(CanExecute = nameof(HasSelectedInspection))]
    private async Task DeleteInspectionAsync()
    {
        if (SelectedInspection is not { } row) return;
        var confirm = _dialog.Show(
            string.Format(Strings.Qm_ConfirmDeleteInspection, row.InspectionNo),
            Strings.Lbl_Delete,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;
        await ExecuteAsync(async () =>
        {
            await _service.DeleteInspectionAsync(row.Dto.Id);
            if (InspectionPage > 1 && Inspections.Count <= 1)
                InspectionPage--;
            _dialog.NotifySuccess(Strings.Qm_DeletedInspection);
            await LoadAllAsync();
        });
    }

    [RelayCommand]
    private async Task InspectionPrevAsync()
    {
        if (InspectionPage <= 1 || IsLoading) return;
        InspectionPage--;
        await LoadInspectionsPageAsync();
    }

    [RelayCommand]
    private async Task InspectionNextAsync()
    {
        if (InspectionPage >= InspectionTotalPages || IsLoading) return;
        InspectionPage++;
        await LoadInspectionsPageAsync();
    }

    private async Task LoadInspectionsPageAsync()
    {
        IsLoading = true;
        try
        {
            var response = await _service.QueryInspectionsAsync(new QualityInspectionQueryRequest
            {
                From = FromDateTime,
                To = ToDateTime,
                DeviceId = DeviceIdFilter,
                Page = InspectionPage,
                PageSize = PageSize,
            });
            ApplyInspections(response);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
        finally
        {
            IsLoading = false;
        }
    }

    // ──────────── NCR 操作 ────────────

    [RelayCommand]
    private async Task NewNcrAsync()
    {
        var template = new NonconformanceDto
        {
            Id = 0,
            Severity = NonconformanceSeverity.Minor,
            Qty = 1,
            Disposition = NonconformanceDisposition.Pending,
            Status = NonconformanceStatus.Open,
            CreatedBy = _userSession.CurrentUserDisplay,
        };
        var result = _dialogs.ShowNonconformanceEditor(template, GetDeviceTuples());
        if (result is null) return;
        await ExecuteAsync(async () =>
        {
            await _service.SaveNonconformanceAsync(result);
            _dialog.NotifySuccess(Strings.Qm_SavedNcr);
            await LoadAllAsync();
        });
    }

    [RelayCommand(CanExecute = nameof(HasSelectedNcr))]
    private async Task EditNcrAsync()
    {
        if (SelectedNcr is not { } row) return;
        var result = _dialogs.ShowNonconformanceEditor(row.Dto, GetDeviceTuples());
        if (result is null) return;
        await ExecuteAsync(async () =>
        {
            await _service.SaveNonconformanceAsync(result);
            _dialog.NotifySuccess(Strings.Qm_SavedNcr);
            await LoadAllAsync();
        });
    }

    [RelayCommand(CanExecute = nameof(HasSelectedNcr))]
    private async Task StartNcrAsync()
    {
        if (SelectedNcr is not { } row) return;
        await ExecuteAsync(async () =>
        {
            await _service.UpdateNonconformanceStatusAsync(row.Dto.Id, NonconformanceStatus.InProgress, null, null, null);
            _dialog.NotifySuccess(Strings.Qm_StatusUpdated);
            await LoadAllAsync();
        });
    }

    [RelayCommand(CanExecute = nameof(HasSelectedNcr))]
    private async Task CloseNcrAsync()
    {
        if (SelectedNcr is not { } row) return;
        var confirm = _dialog.Show(
            string.Format(Strings.Qm_ConfirmCloseNcr, row.NcrNo),
            Strings.Qm_CloseNcr,
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;
        await ExecuteAsync(async () =>
        {
            await _service.UpdateNonconformanceStatusAsync(
                row.Dto.Id, NonconformanceStatus.Closed, row.Dto.Disposition, null, null);
            _dialog.NotifySuccess(Strings.Qm_StatusUpdated);
            await LoadAllAsync();
        });
    }

    [RelayCommand]
    private async Task NcrPrevAsync()
    {
        if (NcrPage <= 1 || IsLoading) return;
        NcrPage--;
        await LoadNcrPageAsync();
    }

    [RelayCommand]
    private async Task NcrNextAsync()
    {
        if (NcrPage >= NcrTotalPages || IsLoading) return;
        NcrPage++;
        await LoadNcrPageAsync();
    }

    private async Task LoadNcrPageAsync()
    {
        IsLoading = true;
        try
        {
            var response = await _service.QueryNonconformancesAsync(new NonconformanceQueryRequest
            {
                From = FromDateTime,
                To = ToDateTime,
                DeviceId = DeviceIdFilter,
                Page = NcrPage,
                PageSize = PageSize,
            });
            ApplyNonconformances(response);
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
        finally
        {
            IsLoading = false;
        }
    }

    // ──────────── 仿真数据（DEBUG） ────────────

    /// <summary>
    /// 是否为 DEBUG 编译版本。绑定到"生成样本"按钮与"持续仿真"开关的 Visibility，
    /// 避免发布版暴露虚拟数据生成功能。Release 编译时折叠。
    /// </summary>
    public bool IsDebugBuild => MainAPP.Helpers.BuildInfo.IsDebug;

    /// <summary>
    /// 生成近 30 天仿真质量数据（检验单 + 不良处置单，含历史时间戳）。
    /// 需工程师及以上角色，确认后经 <see cref="IQualityService"/> 落库（Local/Remote 均走单源仓储）。
    /// </summary>
    [RelayCommand]
    private async Task SeedSampleQualityDataAsync()
    {
        var devices = GetDeviceTuples();
        if (devices.Count == 0)
        {
            _dialog.NotifyWarning(Strings.Msg_AddDevicesDeviceManagementFirst);
            return;
        }

        if (!_userSession.IsEngineerOrAbove)
        {
            _dialog.NotifyWarning(Strings.Msg_InsufficientPermissionEngineerAboveRequired);
            return;
        }

        var confirm = _dialog.Show(
            Strings.Msg_GenerateSampleQualityData,
            Strings.Lbl_GenerateSamples,
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        await ExecuteAsync(async () =>
        {
            var data = SampleDataSeeder.BuildSampleQualityData(devices);
            var saved = await SaveSampleDataAsync(data);
            _dialog.NotifySuccess(string.Format(
                Strings.Prompt_SampleQualityDataGenerated, saved.Inspections, saved.Ncrs));
            await LoadAllAsync();
        });
    }

    /// <summary>
    /// 持续仿真开关（DEBUG）：开启后每 20 秒追加 1-2 条当班检验单及派生 NCR，
    /// 让质量概览/趋势产生"活"的数据流。离开页面自动暂停，回来按开关恢复。
    /// </summary>
    public bool IsLiveSimulation
    {
        get => _isLiveSimulation;
        set
        {
            if (!SetProperty(ref _isLiveSimulation, value)) return;
            if (value) StartSimulationTimer();
            else _simTimer?.Stop();
        }
    }
    private bool _isLiveSimulation;

    private DispatcherTimer? _simTimer;

    private void StartSimulationTimer()
    {
        if (!IsDebugBuild || !_userSession.IsEngineerOrAbove)
        {
            _isLiveSimulation = false;
            OnPropertyChanged(nameof(IsLiveSimulation));
            return;
        }

        _simTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _simTimer.Tick -= OnSimulationTick;
        _simTimer.Tick += OnSimulationTick;
        _simTimer.Start();
    }

    private async void OnSimulationTick(object? sender, EventArgs e)
    {
        if (IsLoading) return;
        var devices = GetDeviceTuples();
        if (devices.Count == 0) return;

        var data = SampleDataSeeder.BuildLiveQualityData(devices);
        await ExecuteAsync(async () =>
        {
            await SaveSampleDataAsync(data);
            await LoadAllAsync();
        });
    }

    /// <summary>把仿真数据包落库：先存检验单拿到 Id，再回填派生 NCR 的 InspectionId。</summary>
    private async Task<(int Inspections, int Ncrs)> SaveSampleDataAsync(SampleDataSeeder.SampleQualityData data)
    {
        var inspectionCount = 0;
        var ncrCount = 0;
        foreach (var bundle in data.Inspections)
        {
            var saved = await _service.SaveInspectionAsync(bundle.Inspection);
            inspectionCount++;
            foreach (var ncr in bundle.Ncrs)
            {
                await _service.SaveNonconformanceAsync(ncr with { InspectionId = saved.Id });
                ncrCount++;
            }
        }

        foreach (var ncr in data.StandaloneNcrs)
        {
            await _service.SaveNonconformanceAsync(ncr);
            ncrCount++;
        }

        return (inspectionCount, ncrCount);
    }

    // ──────────── 辅助 ────────────

    private IReadOnlyList<(string Id, string Name)> GetDeviceTuples()
        => DeviceOptions.Where(d => !string.IsNullOrEmpty(d.Id)).Select(d => (d.Id, d.Name)).ToList();

    private async Task ExecuteAsync(Func<Task> action)
    {
        IsLoading = true;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void NotifyError(Exception ex)
        => _dialog.NotifyError(string.Format(Strings.Qm_OperationFailed, ex.Message));
}
