using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanban.Collector.Core.Data;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using Kanban.Contracts.Metrics;
using MainAPP.Models;
using MainAPP.Resources;
using MainAPP.Services;
using OxyPlot;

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

/// <summary>筛选下拉项（字符串值 + 本地化标签；空值表示全部）。</summary>
public sealed record QualityFilterOption(string Value, string Label);

/// <summary>检验项明细展示行。</summary>
public sealed class QualityItemDisplay
{
    public QualityInspectionItemDto? Dto { get; init; }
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
    public string SourceText => Dto.InspectionId is { } id
        ? string.Format(Strings.Qm_NcrSourceInspection, id)
        : "—";
    public bool HasSourceInspection => Dto.InspectionId.HasValue;
}

/// <summary>过程能力行（格式化数值 + Cpk 语义色）。</summary>
public sealed class QualityCapabilityRow
{
    public string DeviceId { get; init; } = "";
    public string DeviceName { get; init; } = "";
    public string ItemName { get; init; } = "";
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
public partial class QualityViewModel : ObservableObject, IDisposable, INavigationPageLifecycle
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

    public IReadOnlyList<QualityFilterOption> InspectionTypeOptions { get; }
    public IReadOnlyList<QualityFilterOption> InspectionStatusOptions { get; }
    public IReadOnlyList<QualityFilterOption> NcrStatusOptions { get; }
    public IReadOnlyList<QualityFilterOption> NcrDispositionOptions { get; }

    [ObservableProperty] private string _deviceFilter = "";
    [ObservableProperty] private DateTime _fromDate = DateTime.Today.AddDays(-29);
    [ObservableProperty] private DateTime _toDate = DateTime.Today;
    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private bool _isLoading;

    [ObservableProperty] private string _inspectionTypeFilter = "";
    [ObservableProperty] private string _inspectionStatusFilter = "";
    [ObservableProperty] private string _inspectionKeyword = "";
    [ObservableProperty] private bool _inspectionUnclosedOnly = true;

    [ObservableProperty] private string _ncrStatusFilter = "";
    [ObservableProperty] private string _ncrDispositionFilter = "";
    [ObservableProperty] private string _ncrKeyword = "";
    [ObservableProperty] private bool _ncrUnclosedOnly = true;
    [ObservableProperty] private int? _ncrInspectionFilterId;
    [ObservableProperty] private string _ncrInspectionFilterText = "";

    [ObservableProperty] private QualityOverviewDto? _overview;
    [ObservableProperty] private string _overviewRangeText = "";
    [ObservableProperty] private PlotModel? _trendChart;
    [ObservableProperty] private string _capabilitySummaryText = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowSpcChartCommand))]
    private QualityCapabilityRow? _selectedCapability;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GenerateNcrCommand))]
    private QualityItemDisplay? _selectedInspectionItem;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditInspectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseInspectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteInspectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(VoidInspectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(ViewLinkedNcrsCommand))]
    private QualityInspectionRow? _selectedInspection;

    [ObservableProperty] private int _inspectionPage = 1;
    [ObservableProperty] private int _inspectionTotal;
    [ObservableProperty] private int _inspectionTotalPages = 1;
    [ObservableProperty] private string _inspectionSummary = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditNcrCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartNcrCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseNcrCommand))]
    [NotifyCanExecuteChangedFor(nameof(NavigateToInspectionCommand))]
    private NonconformanceRow? _selectedNcr;

    [ObservableProperty] private int _ncrPage = 1;
    [ObservableProperty] private int _ncrTotal;
    [ObservableProperty] private int _ncrTotalPages = 1;
    [ObservableProperty] private string _ncrSummary = "";

    public bool HasLinkedNcrFilter => NcrInspectionFilterId.HasValue;

    public string InspectionCountText => Overview?.InspectionCount.ToString("N0") ?? "0";
    public string FailCountText => Overview?.FailCount.ToString("N0") ?? "0";
    public string PendingCountText => Overview?.PendingCount.ToString("N0") ?? "0";
    public string OpenInspectionCountText => Overview?.OpenInspectionCount.ToString("N0") ?? "0";
    public string PassRateText => Overview is { } ov && ov.PassCount + ov.FailCount > 0
        ? QualityDisplay.Percent(ov.PassRate)
        : "—";
    public Brush PassRateBrush => Overview is { } ov && ov.PassCount + ov.FailCount > 0
        ? (ov.PassRate >= QualityThresholds.InspectionPassRateGood
            ? QualityDisplay.SuccessBrush
            : ov.PassRate >= QualityThresholds.InspectionPassRateWarning
                ? QualityDisplay.WarningBrush
                : QualityDisplay.DangerBrush)
        : QualityDisplay.NeutralBrush;
    public string OpenNcrCountText => Overview?.OpenNonconformanceCount.ToString("N0") ?? "0";
    public string NcrTotalText => Overview?.NonconformanceCount.ToString("N0") ?? "0";
    public string NcrQtyText => Overview?.NonconformanceQty.ToString("N0") ?? "0";

    public bool CanEditInspection => SelectedInspection is { Dto.Status: QualityInspectionStatus.Open };
    public bool CanCloseInspection => SelectedInspection is { Dto.Status: QualityInspectionStatus.Open };
    public bool CanDeleteInspection => SelectedInspection is { Dto.Status: QualityInspectionStatus.Open }
                                        && _userSession.IsEngineerOrAbove;
    public bool CanVoidInspection => SelectedInspection is { Dto.Status: not QualityInspectionStatus.Void }
                                      && _userSession.IsEngineerOrAbove;

    public bool CanEditNcr => SelectedNcr is { Dto.Status: not NonconformanceStatus.Closed };
    public bool CanStartNcr => SelectedNcr is { Dto.Status: NonconformanceStatus.Open };
    public bool CanCloseNcr => SelectedNcr is { Dto.Status: not NonconformanceStatus.Closed };
    public bool CanShowSpcChart => SelectedCapability is not null;
    public bool CanGenerateNcr => SelectedInspection is { Dto.Status: not QualityInspectionStatus.Void }
                                  && SelectedInspectionItem is { Dto.Result: QualityInspectionResult.Fail };
    public bool CanNavigateToInspection => SelectedNcr is { Dto.InspectionId: not null };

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
        _userSession.PropertyChanged += OnUserSessionPropertyChanged;

        foreach (var device in _deviceRepository.GetDevicesSnapshot())
            DeviceOptions.Add(new DeviceFilterOption(device.Id, device.Name));

        InspectionTypeOptions =
        [
            new("", Strings.Qm_FilterAll),
            new(nameof(QualityInspectionType.IQC), QualityDisplay.TypeText(QualityInspectionType.IQC)),
            new(nameof(QualityInspectionType.IPQC), QualityDisplay.TypeText(QualityInspectionType.IPQC)),
            new(nameof(QualityInspectionType.FQC), QualityDisplay.TypeText(QualityInspectionType.FQC)),
            new(nameof(QualityInspectionType.OQC), QualityDisplay.TypeText(QualityInspectionType.OQC)),
            new(nameof(QualityInspectionType.FirstArticle), QualityDisplay.TypeText(QualityInspectionType.FirstArticle)),
        ];
        InspectionStatusOptions =
        [
            new("", Strings.Qm_FilterAll),
            new(nameof(QualityInspectionStatus.Open), QualityDisplay.InspectionStatusText(QualityInspectionStatus.Open)),
            new(nameof(QualityInspectionStatus.Closed), QualityDisplay.InspectionStatusText(QualityInspectionStatus.Closed)),
            new(nameof(QualityInspectionStatus.Void), QualityDisplay.InspectionStatusText(QualityInspectionStatus.Void)),
        ];
        NcrStatusOptions =
        [
            new("", Strings.Qm_FilterAll),
            new(nameof(NonconformanceStatus.Open), QualityDisplay.NcrStatusText(NonconformanceStatus.Open)),
            new(nameof(NonconformanceStatus.InProgress), QualityDisplay.NcrStatusText(NonconformanceStatus.InProgress)),
            new(nameof(NonconformanceStatus.Closed), QualityDisplay.NcrStatusText(NonconformanceStatus.Closed)),
        ];
        NcrDispositionOptions =
        [
            new("", Strings.Qm_FilterAll),
            new(nameof(NonconformanceDisposition.Pending), QualityDisplay.DispositionText(NonconformanceDisposition.Pending)),
            new(nameof(NonconformanceDisposition.Rework), QualityDisplay.DispositionText(NonconformanceDisposition.Rework)),
            new(nameof(NonconformanceDisposition.Scrap), QualityDisplay.DispositionText(NonconformanceDisposition.Scrap)),
            new(nameof(NonconformanceDisposition.Concession), QualityDisplay.DispositionText(NonconformanceDisposition.Concession)),
            new(nameof(NonconformanceDisposition.Return), QualityDisplay.DispositionText(NonconformanceDisposition.Return)),
        ];
    }

    private void OnUserSessionPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(UserSession.IsEngineerOrAbove)
            or nameof(UserSession.CurrentUser) or nameof(UserSession.CurrentRole))
        {
            DeleteInspectionCommand.NotifyCanExecuteChanged();
            VoidInspectionCommand.NotifyCanExecuteChanged();
        }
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

    /// <summary>释放事件订阅与仿真定时器（避免 UserSession / DispatcherTimer 泄漏）。</summary>
    public void Dispose()
    {
        _simTimer?.Stop();
        if (_simTimer is not null)
            _simTimer.Tick -= OnSimulationTick;
        _userSession.PropertyChanged -= OnUserSessionPropertyChanged;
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
        InspectionTypeFilter = "";
        InspectionStatusFilter = "";
        InspectionKeyword = "";
        InspectionUnclosedOnly = true;
        NcrStatusFilter = "";
        NcrDispositionFilter = "";
        NcrKeyword = "";
        NcrUnclosedOnly = true;
        ClearLinkedNcrFilter();
        await QueryAsync();
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAllAsync();

    [RelayCommand]
    private async Task SearchInspectionsAsync()
    {
        InspectionPage = 1;
        IsLoading = true;
        try
        {
            var response = await _service.QueryInspectionsAsync(BuildInspectionQuery(InspectionPage, PageSize));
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

    [RelayCommand]
    private async Task SearchNcrsAsync()
    {
        NcrPage = 1;
        IsLoading = true;
        try
        {
            var response = await _service.QueryNonconformancesAsync(BuildNcrQuery(NcrPage, PageSize));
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

    [RelayCommand]
    private async Task ClearLinkedNcrFilterAsync()
    {
        ClearLinkedNcrFilter();
        await SearchNcrsAsync();
    }

    private void ClearLinkedNcrFilter()
    {
        NcrInspectionFilterId = null;
        NcrInspectionFilterText = "";
    }

    private string? DeviceIdFilter => string.IsNullOrWhiteSpace(DeviceFilter) ? null : DeviceFilter;

    private DateTime FromDateTime => FromDate.Date;

    // 结束日期取当日最后一 tick（原 AddSeconds(-1) 会丢掉 23:59:59 这一秒内的数据）。
    private DateTime ToDateTime => ToDate.Date.AddDays(1).AddTicks(-1);

    private static TEnum? ParseEnumFilter<TEnum>(string? value) where TEnum : struct, Enum
        => Enum.TryParse<TEnum>(value, out var parsed) ? parsed : null;

    private QualityInspectionQueryRequest BuildInspectionQuery(int page, int pageSize) => new()
    {
        From = FromDateTime,
        To = ToDateTime,
        DeviceId = DeviceIdFilter,
        Type = ParseEnumFilter<QualityInspectionType>(InspectionTypeFilter),
        Status = ParseEnumFilter<QualityInspectionStatus>(InspectionStatusFilter),
        Keyword = string.IsNullOrWhiteSpace(InspectionKeyword) ? null : InspectionKeyword.Trim(),
        UnclosedOnly = InspectionUnclosedOnly,
        Page = page,
        PageSize = pageSize,
    };

    private NonconformanceQueryRequest BuildNcrQuery(int page, int pageSize) => new()
    {
        From = FromDateTime,
        To = ToDateTime,
        DeviceId = DeviceIdFilter,
        InspectionId = NcrInspectionFilterId,
        Status = ParseEnumFilter<NonconformanceStatus>(NcrStatusFilter),
        Disposition = ParseEnumFilter<NonconformanceDisposition>(NcrDispositionFilter),
        Keyword = string.IsNullOrWhiteSpace(NcrKeyword) ? null : NcrKeyword.Trim(),
        UnclosedOnly = NcrUnclosedOnly,
        Page = page,
        PageSize = pageSize,
    };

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
            var inspectionsTask = _service.QueryInspectionsAsync(BuildInspectionQuery(InspectionPage, PageSize));
            var ncrsTask = _service.QueryNonconformancesAsync(BuildNcrQuery(NcrPage, PageSize));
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
        TrendChart = ChartService.BuildQualityTrendChart(overview.Trend);
        CapabilitySummaryText = overview.CapabilityTotal > overview.Capabilities.Count
            ? string.Format(Strings.Qm_CapabilityTruncated, overview.Capabilities.Count, overview.CapabilityTotal)
            : string.Format(Strings.Qm_CapabilityTotal, overview.CapabilityTotal);
        Capabilities.Clear();
        foreach (var cap in overview.Capabilities)
        {
            var cpk = cap.Cpk;
            Capabilities.Add(new QualityCapabilityRow
            {
                DeviceId = cap.DeviceId,
                DeviceName = string.IsNullOrWhiteSpace(cap.DeviceName) ? cap.DeviceId : cap.DeviceName,
                ItemName = cap.ItemName,
                ItemDisplay = string.IsNullOrWhiteSpace(cap.Unit) ? cap.ItemName : $"{cap.ItemName} ({cap.Unit})",
                SampleCount = cap.SampleCount,
                MeanText = QualityDisplay.Number(cap.Mean, "0.###"),
                StdDevText = QualityDisplay.Number(cap.StdDev, "0.###"),
                CpText = QualityDisplay.Number(cap.Cp, "0.00"),
                CpkText = QualityDisplay.Number(cap.Cpk, "0.00"),
                CpkBrush = cpk is null
                    ? QualityDisplay.NeutralBrush
                    : cpk.Value >= QualityThresholds.CpkGood
                        ? QualityDisplay.SuccessBrush
                        : cpk.Value >= QualityThresholds.CpkWarning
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
        OnPropertyChanged(nameof(CapabilitySummaryText));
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
            Dto = item,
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
        SelectedInspectionItem = null;
        if (value is null) return;
        foreach (var item in value.Items)
            SelectedInspectionItems.Add(item);
        GenerateNcrCommand.NotifyCanExecuteChanged();
        ViewLinkedNcrsCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HasSelectedInspection));
    }

    partial void OnSelectedInspectionItemChanged(QualityItemDisplay? value)
    {
        GenerateNcrCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedNcrChanged(NonconformanceRow? value)
    {
        EditNcrCommand.NotifyCanExecuteChanged();
        StartNcrCommand.NotifyCanExecuteChanged();
        CloseNcrCommand.NotifyCanExecuteChanged();
        NavigateToInspectionCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HasSelectedNcr));
    }

    partial void OnNcrInspectionFilterIdChanged(int? value)
    {
        OnPropertyChanged(nameof(HasLinkedNcrFilter));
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
            var saved = await _service.SaveInspectionAsync(result);
            RecordLocalAudit("Quality.Inspection.Upsert", "QualityInspection", saved.Id.ToString(),
                Strings.Audit_Detail_QualityInspectionAdd,
                after: new { saved.InspectionNo, saved.Result, saved.DeviceId, ItemCount = saved.Items.Count });
            _dialog.NotifySuccess(Strings.Qm_SavedInspection);
            await LoadAllAsync();
        });
    }

    [RelayCommand(CanExecute = nameof(CanEditInspection))]
    private async Task EditInspectionAsync()
    {
        if (SelectedInspection is not { } row) return;
        if (row.Dto.Status != QualityInspectionStatus.Open)
        {
            _dialog.NotifyWarning(Strings.Qm_LockedInspection);
            return;
        }
        var result = _dialogs.ShowInspectionEditor(row.Dto, GetDeviceTuples());
        if (result is null) return;
        await ExecuteAsync(async () =>
        {
            var saved = await _service.SaveInspectionAsync(result);
            RecordLocalAudit("Quality.Inspection.Upsert", "QualityInspection", saved.Id.ToString(),
                Strings.Audit_Detail_QualityInspectionUpdate,
                before: new { Status = row.Dto.Status.ToString(), Result = row.Dto.Result.ToString() },
                after: new { saved.InspectionNo, saved.Result, saved.DeviceId, ItemCount = saved.Items.Count });
            _dialog.NotifySuccess(Strings.Qm_SavedInspection);
            await LoadAllAsync();
        });
    }

    [RelayCommand(CanExecute = nameof(CanCloseInspection))]
    private async Task CloseInspectionAsync()
    {
        if (SelectedInspection is not { } row) return;
        if (row.Dto.Status != QualityInspectionStatus.Open) return;
        // 待判定（无有效测量值）不允许关单，避免"无结论即归档"（与仓储 CloseInspection 校验同口径）。
        if (row.Dto.Result == QualityInspectionResult.Pending)
        {
            _dialog.NotifyWarning(Strings.Qm_ClosePendingBlocked);
            return;
        }
        var confirm = _dialog.Show(
            string.Format(Strings.Qm_ConfirmCloseInspection, row.InspectionNo),
            Strings.Qm_CloseInspection,
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;
        await ExecuteAsync(async () =>
        {
            var closed = await _service.CloseInspectionAsync(row.Dto.Id);
            RecordLocalAudit("Quality.Inspection.Close", "QualityInspection", row.Dto.Id.ToString(),
                Strings.Audit_Detail_QualityInspectionClose,
                before: new { Status = row.Dto.Status.ToString(), Result = row.Dto.Result.ToString() },
                after: new { Status = closed?.Status.ToString(), Result = closed?.Result.ToString() });
            _dialog.NotifySuccess(Strings.Qm_StatusUpdated);
            await LoadAllAsync();
        });
    }

    /// <summary>作废检验单（工程师及以上）：保留记录但不再计入统计，且不可再编辑。</summary>
    [RelayCommand(CanExecute = nameof(CanVoidInspection))]
    private async Task VoidInspectionAsync()
    {
        if (SelectedInspection is not { } row) return;
        if (!_userSession.IsEngineerOrAbove)
        {
            _dialog.NotifyWarning(Strings.Msg_InsufficientPermissionEngineerAboveRequired);
            return;
        }
        if (row.Dto.Status == QualityInspectionStatus.Void) return;
        var confirm = _dialog.Show(
            string.Format(Strings.Qm_ConfirmVoidInspection, row.InspectionNo),
            Strings.Qm_VoidInspection,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;
        await ExecuteAsync(async () =>
        {
            var voided = await _service.VoidInspectionAsync(row.Dto.Id);
            RecordLocalAudit("Quality.Inspection.Void", "QualityInspection", row.Dto.Id.ToString(),
                Strings.Audit_Detail_QualityInspectionVoid,
                before: new { Status = row.Dto.Status.ToString(), Result = row.Dto.Result.ToString() },
                after: new { Status = voided?.Status.ToString() });
            _dialog.NotifySuccess(Strings.Qm_VoidedInspection);
            await LoadAllAsync();
        });
    }

    [RelayCommand(CanExecute = nameof(CanDeleteInspection))]
    private async Task DeleteInspectionAsync()
    {
        if (SelectedInspection is not { } row) return;
        // 物理删除仅限工程师及以上、且仅限未关闭草稿；已关闭/已作废请走作废或保留。
        if (!_userSession.IsEngineerOrAbove)
        {
            _dialog.NotifyWarning(Strings.Msg_InsufficientPermissionEngineerAboveRequired);
            return;
        }
        if (row.Dto.Status != QualityInspectionStatus.Open)
        {
            _dialog.NotifyWarning(Strings.Qm_LockedInspection);
            return;
        }
        var confirm = _dialog.Show(
            string.Format(Strings.Qm_ConfirmDeleteInspection, row.InspectionNo),
            Strings.Lbl_Delete,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;
        await ExecuteAsync(async () =>
        {
            await _service.DeleteInspectionAsync(row.Dto.Id);
            RecordLocalAudit("Quality.Inspection.Delete", "QualityInspection", row.Dto.Id.ToString(),
                Strings.Audit_Detail_QualityInspectionDelete,
                before: new { row.Dto.InspectionNo, Status = row.Dto.Status.ToString() });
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
            var response = await _service.QueryInspectionsAsync(BuildInspectionQuery(InspectionPage, PageSize));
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
            var saved = await _service.SaveNonconformanceAsync(result);
            RecordLocalAudit("Quality.Ncr.Upsert", "Nonconformance", saved.Id.ToString(),
                Strings.Audit_Detail_QualityNcrAdd,
                after: new { saved.NcrNo, saved.DefectName, saved.Severity, saved.Disposition, saved.Status });
            _dialog.NotifySuccess(Strings.Qm_SavedNcr);
            await LoadAllAsync();
        });
    }

    [RelayCommand(CanExecute = nameof(CanEditNcr))]
    private async Task EditNcrAsync()
    {
        if (SelectedNcr is not { } row) return;
        if (row.Dto.Status == NonconformanceStatus.Closed)
        {
            _dialog.NotifyWarning(Strings.Qm_LockedNcr);
            return;
        }
        var result = _dialogs.ShowNonconformanceEditor(row.Dto, GetDeviceTuples());
        if (result is null) return;
        await ExecuteAsync(async () =>
        {
            var saved = await _service.SaveNonconformanceAsync(result);
            RecordLocalAudit("Quality.Ncr.Upsert", "Nonconformance", saved.Id.ToString(),
                Strings.Audit_Detail_QualityNcrUpdate,
                before: new { Status = row.Dto.Status.ToString(), Disposition = row.Dto.Disposition.ToString() },
                after: new { saved.NcrNo, saved.DefectName, saved.Severity, saved.Disposition, saved.Status });
            _dialog.NotifySuccess(Strings.Qm_SavedNcr);
            await LoadAllAsync();
        });
    }

    [RelayCommand(CanExecute = nameof(CanStartNcr))]
    private async Task StartNcrAsync()
    {
        if (SelectedNcr is not { } row) return;
        // 仅待处理（Open）可开始处理；处理中不重复触发，已关闭须先重新打开。
        if (row.Dto.Status != NonconformanceStatus.Open) return;
        await ExecuteAsync(async () =>
        {
            var updated = await _service.UpdateNonconformanceStatusAsync(
                row.Dto.Id, NonconformanceStatus.InProgress, null, null, null);
            RecordLocalAudit("Quality.Ncr.UpdateStatus", "Nonconformance", row.Dto.Id.ToString(),
                string.Format(Strings.Audit_Detail_QualityNcrStatus, Strings.Qm_NcrStatus_InProgress),
                before: new { Status = row.Dto.Status.ToString() },
                after: new { Status = updated?.Status.ToString(), updated?.Disposition });
            _dialog.NotifySuccess(Strings.Qm_StatusUpdated);
            await LoadAllAsync();
        });
    }

    /// <summary>关闭处置单：弹出关闭对话框强制补全处置方式/原因分析/纠正措施/负责人，取消则不关单。</summary>
    [RelayCommand(CanExecute = nameof(CanCloseNcr))]
    private async Task CloseNcrAsync()
    {
        if (SelectedNcr is not { } row) return;
        if (row.Dto.Status == NonconformanceStatus.Closed) return;
        var result = _dialogs.ShowNcrCloseEditor(row.Dto, GetDeviceTuples());
        if (result is null) return;
        await ExecuteAsync(async () =>
        {
            var updated = await _service.UpdateNonconformanceStatusAsync(
                row.Dto.Id, NonconformanceStatus.Closed, result.Disposition, result.RootCause, result.Action, result.Owner);
            RecordLocalAudit("Quality.Ncr.UpdateStatus", "Nonconformance", row.Dto.Id.ToString(),
                string.Format(Strings.Audit_Detail_QualityNcrStatus, Strings.Qm_NcrStatus_Closed),
                before: new { Status = row.Dto.Status.ToString(), Disposition = row.Dto.Disposition.ToString() },
                after: new { Status = updated?.Status.ToString(), updated?.Disposition, updated?.Owner });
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
            var response = await _service.QueryNonconformancesAsync(BuildNcrQuery(NcrPage, PageSize));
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

    // ──────────── 检验 → NCR 互跳与控制图 ────────────

    /// <summary>选中不合格检验项 → 一键生成关联 NCR（自动带入设备/批次/SN/检验项/产品编码）。</summary>
    [RelayCommand(CanExecute = nameof(CanGenerateNcr))]
    private async Task GenerateNcrAsync()
    {
        if (SelectedInspection is not { } insp || SelectedInspectionItem is not { Dto: { } item } || item.Result != QualityInspectionResult.Fail)
        {
            _dialog.NotifyWarning(Strings.Qm_GenerateNcrRequiresFailedItem);
            return;
        }
        var measurementsText = item.Measurements.Count == 0
            ? "—"
            : string.Join(", ", item.Measurements.Select(v => v.ToString("0.####", CultureInfo.InvariantCulture)));
        var template = new NonconformanceDto
        {
            Id = 0,
            InspectionId = insp.Dto.Id,
            ItemName = item.ItemName,
            DeviceId = insp.Dto.DeviceId,
            DeviceName = insp.Dto.DeviceName,
            ProductCode = insp.Dto.ProductCode,
            BatchNo = insp.Dto.BatchNo,
            Sn = insp.Dto.Sn,
            DefectName = string.Format(Strings.Qm_NcrDefectAutoFormat, item.ItemName),
            Description = string.Format(
                Strings.Qm_NcrAutoDescription,
                item.ItemName,
                FormatLimit(item.LowerLimit),
                FormatLimit(item.UpperLimit),
                measurementsText),
            Severity = NonconformanceSeverity.Major,
            Qty = 1,
            Disposition = NonconformanceDisposition.Pending,
            Status = NonconformanceStatus.Open,
            CreatedBy = _userSession.CurrentUserDisplay,
        };
        var result = _dialogs.ShowNonconformanceEditor(template, GetDeviceTuples());
        if (result is null) return;
        await ExecuteAsync(async () =>
        {
            var saved = await _service.SaveNonconformanceAsync(result);
            RecordLocalAudit("Quality.Ncr.Upsert", "Nonconformance", saved.Id.ToString(),
                Strings.Audit_Detail_QualityNcrAdd,
                after: new { saved.NcrNo, saved.DefectName, saved.InspectionId, saved.ItemName, saved.Status });
            _dialog.NotifySuccess(Strings.Qm_NcrGenerated);
            await LoadAllAsync();
        });
    }

    /// <summary>从 NCR 跳转到其来源检验单（切到检验单页签、定位并选中）。</summary>
    [RelayCommand(CanExecute = nameof(CanNavigateToInspection))]
    private async Task NavigateToInspectionAsync()
    {
        if (SelectedNcr is not { } row || row.Dto.InspectionId is not { } inspectionId) return;
        await ExecuteAsync(async () =>
        {
            var dto = await _service.GetInspectionAsync(inspectionId);
            if (dto is null)
            {
                _dialog.NotifyWarning(Strings.Qm_LinkedInspectionNotFound);
                return;
            }
            SelectedTabIndex = 1;
            InspectionTypeFilter = "";
            InspectionStatusFilter = "";
            InspectionUnclosedOnly = false;
            InspectionKeyword = dto.InspectionNo;
            if (dto.CreatedAt.Date < FromDate.Date) FromDate = dto.CreatedAt.Date;
            if (dto.CreatedAt.Date > ToDate.Date) ToDate = dto.CreatedAt.Date;
            if (!string.IsNullOrEmpty(dto.DeviceId) && DeviceOptions.Any(d => d.Id == dto.DeviceId))
                DeviceFilter = dto.DeviceId;
            InspectionPage = 1;
            await LoadAllAsync();
            SelectedInspection = Inspections.FirstOrDefault(r => r.Dto.Id == dto.Id);
        });
    }

    /// <summary>从检验单跳到其关联 NCR 列表（切换 NCR 页签并附加检验单过滤）。</summary>
    [RelayCommand(CanExecute = nameof(HasSelectedInspection))]
    private async Task ViewLinkedNcrsAsync()
    {
        if (SelectedInspection is not { } row) return;
        NcrStatusFilter = "";
        NcrDispositionFilter = "";
        NcrKeyword = "";
        NcrUnclosedOnly = false;
        NcrInspectionFilterId = row.Dto.Id;
        NcrInspectionFilterText = string.Format(Strings.Qm_LinkedInspectionFilter, row.InspectionNo);
        NcrPage = 1;
        SelectedTabIndex = 2;
        await LoadNcrPageAsync();
    }

    /// <summary>能力行 → SPC I-MR 控制图（服务端单源计算，前端只展示）。</summary>
    [RelayCommand(CanExecute = nameof(CanShowSpcChart))]
    private async Task ShowSpcChartAsync()
    {
        if (SelectedCapability is not { } row) return;
        await ExecuteAsync(async () =>
        {
            var chart = await _service.GetSpcChartAsync(new QualitySpcChartRequest
            {
                DeviceId = row.DeviceId,
                ItemName = row.ItemName,
                From = FromDateTime,
                To = ToDateTime,
            });
            if (chart is null || chart.SampleCount == 0)
            {
                _dialog.NotifyWarning(Strings.Qm_SpcNoData);
                return;
            }
            _dialogs.ShowSpcChart(chart);
        });
    }

    // ──────────── CSV 导出 ────────────

    [RelayCommand]
    private Task ExportInspectionsAsync() => ExportCsvAsync(
        Strings.Qm_ExportInspections,
        $"quality_inspections_{DateTime.Now:yyyyMMddHHmmss}.csv",
        async () =>
        {
            var all = await QueryAllInspectionsAsync();
            if (all.Count == 0)
            {
                _dialog.NotifyWarning(Strings.Qm_ExportEmpty);
                return null;
            }
            return QualityCsvExport.BuildInspectionsCsv(all);
        });

    [RelayCommand]
    private Task ExportNcrsAsync() => ExportCsvAsync(
        Strings.Qm_ExportNcrs,
        $"quality_ncrs_{DateTime.Now:yyyyMMddHHmmss}.csv",
        async () =>
        {
            var all = await QueryAllNcrsAsync();
            if (all.Count == 0)
            {
                _dialog.NotifyWarning(Strings.Qm_ExportEmpty);
                return null;
            }
            return QualityCsvExport.BuildNonconformancesCsv(all);
        });

    [RelayCommand]
    private Task ExportCapabilitiesAsync()
    {
        var capabilities = Overview?.Capabilities;
        if (capabilities is null || capabilities.Count == 0)
        {
            _dialog.NotifyWarning(Strings.Qm_ExportEmpty);
            return Task.CompletedTask;
        }
        return ExportCsvAsync(
            Strings.Qm_ExportCapabilities,
            $"quality_capabilities_{DateTime.Now:yyyyMMddHHmmss}.csv",
            () => Task.FromResult<string?>(QualityCsvExport.BuildCapabilitiesCsv(capabilities)));
    }

    private async Task ExportCsvAsync(string title, string defaultFileName, Func<Task<string?>> buildCsv)
    {
        string? csv = null;
        await ExecuteAsync(async () => csv = await buildCsv());
        if (string.IsNullOrEmpty(csv)) return;

        var path = _dialog.ShowSaveFileDialog(title, defaultFileName, Strings.Msg_CSVFilesCsvAllFiles);
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            await Task.Run(() => File.WriteAllText(path, csv, new UTF8Encoding(true)));
            _dialog.NotifySuccess(string.Format(Strings.Qm_Exported, path));
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
    }

    private async Task<List<QualityInspectionDto>> QueryAllInspectionsAsync()
    {
        const int exportPageSize = 200;
        var all = new List<QualityInspectionDto>();
        for (var page = 1; page <= 50; page++)
        {
            var response = await _service.QueryInspectionsAsync(BuildInspectionQuery(page, exportPageSize));
            all.AddRange(response.Items);
            if (all.Count >= response.Total || response.Items.Count == 0)
                break;
        }
        return all;
    }

    private async Task<List<NonconformanceDto>> QueryAllNcrsAsync()
    {
        const int exportPageSize = 200;
        var all = new List<NonconformanceDto>();
        for (var page = 1; page <= 50; page++)
        {
            var response = await _service.QueryNonconformancesAsync(BuildNcrQuery(page, exportPageSize));
            all.AddRange(response.Items);
            if (all.Count >= response.Total || response.Items.Count == 0)
                break;
        }
        return all;
    }

    private static string FormatLimit(double? value)
        => value.HasValue ? value.Value.ToString("0.###", CultureInfo.InvariantCulture) : "—";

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

    /// <summary>
    /// 本地模式补记审计（与远程管理 Hub 的 Quality.* 审计动作同名同构）；
    /// 远程模式由 Collector 管理 Hub 统一记录，这里跳过避免同一操作重复审计。
    /// </summary>
    private void RecordLocalAudit(
        string action,
        string targetType,
        string? targetId,
        string detail,
        object? before = null,
        object? after = null)
    {
        if (_service.IsRemote) return;
        AuditLog.Record(action, targetType, targetId, detail: detail, before: before, after: after);
    }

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
