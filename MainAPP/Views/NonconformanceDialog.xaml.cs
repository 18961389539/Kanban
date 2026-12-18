using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using MainAPP.Resources;

namespace MainAPP.Views;

/// <summary>不良处置单（NCR）编辑对话框（新增 / 编辑）。</summary>
public partial class NonconformanceDialog : Window, INotifyPropertyChanged
{
    private string? _selectedDeviceId;
    private string _defectName = "";
    private NonconformanceSeverity _selectedSeverity = NonconformanceSeverity.Minor;
    private string _qtyText = "1";
    private NonconformanceDisposition _selectedDisposition = NonconformanceDisposition.Pending;
    private NonconformanceStatus _selectedStatus = NonconformanceStatus.Open;
    private string _batchNo = "";
    private string _sn = "";
    private string _owner = "";
    private string _description = "";
    private string _rootCause = "";
    private string _action = "";

    private readonly NonconformanceDto? _template;
    private readonly string _deviceName = "";

    public ObservableCollection<DeviceOption> AvailableDevices { get; } = [];

    public IReadOnlyList<QualityEnumOption<NonconformanceSeverity>> SeverityOptions { get; } =
    [
        new(NonconformanceSeverity.Minor, Strings.Qm_Sev_Minor),
        new(NonconformanceSeverity.Major, Strings.Qm_Sev_Major),
        new(NonconformanceSeverity.Critical, Strings.Qm_Sev_Critical),
    ];

    public IReadOnlyList<QualityEnumOption<NonconformanceDisposition>> DispositionOptions { get; } =
    [
        new(NonconformanceDisposition.Pending, Strings.Qm_Disp_Pending),
        new(NonconformanceDisposition.Rework, Strings.Qm_Disp_Rework),
        new(NonconformanceDisposition.Scrap, Strings.Qm_Disp_Scrap),
        new(NonconformanceDisposition.Concession, Strings.Qm_Disp_Concession),
        new(NonconformanceDisposition.Return, Strings.Qm_Disp_Return),
    ];

    public IReadOnlyList<QualityEnumOption<NonconformanceStatus>> StatusOptions { get; } =
    [
        new(NonconformanceStatus.Open, Strings.Qm_NcrStatus_Open),
        new(NonconformanceStatus.InProgress, Strings.Qm_NcrStatus_InProgress),
        new(NonconformanceStatus.Closed, Strings.Qm_NcrStatus_Closed),
    ];

    public NonconformanceDialog(NonconformanceDto? template, IReadOnlyList<(string Id, string Name)> devices)
    {
        InitializeComponent();
        DataContext = this;
        _template = template;

        foreach (var (id, name) in devices)
            AvailableDevices.Add(new DeviceOption { Id = id, Name = name });

        if (template is not null)
        {
            Title = template.Id > 0 ? Strings.Qm_EditNcr : Strings.Qm_NewNcr;
            _selectedDeviceId = template.DeviceId;
            _deviceName = template.DeviceName;
            _defectName = template.DefectName;
            _selectedSeverity = template.Severity;
            _qtyText = Math.Max(1, template.Qty).ToString();
            _selectedDisposition = template.Disposition;
            _selectedStatus = template.Status;
            _batchNo = template.BatchNo ?? "";
            _sn = template.Sn ?? "";
            _owner = template.Owner ?? "";
            _description = template.Description ?? "";
            _rootCause = template.RootCause ?? "";
            _action = template.Action ?? "";
        }
        else
        {
            Title = Strings.Qm_NewNcr;
        }

        if (string.IsNullOrWhiteSpace(_selectedDeviceId) && AvailableDevices.Count > 0)
            _selectedDeviceId = AvailableDevices[0].Id;
    }

    public string? SelectedDeviceId { get => _selectedDeviceId; set => SetField(ref _selectedDeviceId, value); }
    public string DefectName { get => _defectName; set => SetField(ref _defectName, value); }
    public NonconformanceSeverity SelectedSeverity { get => _selectedSeverity; set => SetField(ref _selectedSeverity, value); }
    public string QtyText { get => _qtyText; set => SetField(ref _qtyText, value); }
    public NonconformanceDisposition SelectedDisposition { get => _selectedDisposition; set => SetField(ref _selectedDisposition, value); }
    public NonconformanceStatus SelectedStatus { get => _selectedStatus; set => SetField(ref _selectedStatus, value); }
    public string BatchNo { get => _batchNo; set => SetField(ref _batchNo, value); }
    public string Sn { get => _sn; set => SetField(ref _sn, value); }
    public string OwnerName { get => _owner; set => SetField(ref _owner, value); }
    public string Description { get => _description; set => SetField(ref _description, value); }
    public string RootCause { get => _rootCause; set => SetField(ref _rootCause, value); }
    public string Action { get => _action; set => SetField(ref _action, value); }

    /// <summary>用户确认后的不良处置单 DTO；仅 ShowDialog 返回 true 时有效。</summary>
    public NonconformanceDto? Result { get; private set; }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(SelectedDeviceId))
        {
            ShowError(Strings.Qm_ValidationDevice);
            return;
        }
        if (string.IsNullOrWhiteSpace(DefectName))
        {
            ShowError(Strings.Qm_ValidationDefect);
            return;
        }
        if (!int.TryParse(QtyText.Trim(), out var qty) || qty <= 0)
        {
            ShowError(Strings.Qm_ValidationQty);
            return;
        }

        var deviceName = AvailableDevices.FirstOrDefault(d => d.Id == SelectedDeviceId)?.Name ?? _deviceName;
        Result = new NonconformanceDto
        {
            Id = _template?.Id ?? 0,
            NcrNo = _template?.NcrNo ?? "",
            InspectionId = _template?.InspectionId,
            ItemName = _template?.ItemName,
            DeviceId = SelectedDeviceId!,
            DeviceName = deviceName,
            Sn = NullIfBlank(Sn),
            BatchNo = NullIfBlank(BatchNo),
            ProductCode = _template?.ProductCode,
            DefectName = DefectName.Trim(),
            Description = NullIfBlank(Description),
            Severity = SelectedSeverity,
            Qty = qty,
            Disposition = SelectedDisposition,
            Status = SelectedStatus,
            Owner = NullIfBlank(OwnerName),
            RootCause = NullIfBlank(RootCause),
            Action = NullIfBlank(Action),
            CreatedBy = _template?.CreatedBy,
            CreatedAt = _template?.CreatedAt ?? default,
            UpdatedAt = _template?.UpdatedAt ?? default,
            ClosedAt = _template?.ClosedAt,
        };
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private static string? NullIfBlank(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
