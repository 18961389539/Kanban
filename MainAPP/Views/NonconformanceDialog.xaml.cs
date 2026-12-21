using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using MainAPP.Resources;

namespace MainAPP.Views;

/// <summary>
/// 不良处置单（NCR）编辑 / 关闭对话框。
/// - 编辑模式：基础字段可改，状态不由对话框修改（状态只经"开始处理 / 关闭"流转）；
/// - 关闭模式（requireCloseFields=true）：基础字段只读，必须补全处置方式（非待定）、原因分析、
///   纠正措施与负责人，确认后返回 Status=Closed 的 DTO。
/// </summary>
public partial class NonconformanceDialog : Window, INotifyPropertyChanged
{
    private string? _selectedDeviceId;
    private string _defectName = "";
    private NonconformanceSeverity _selectedSeverity = NonconformanceSeverity.Minor;
    private string _qtyText = "1";
    private NonconformanceDisposition _selectedDisposition = NonconformanceDisposition.Pending;
    private string _batchNo = "";
    private string _sn = "";
    private string _owner = "";
    private string _description = "";
    private string _rootCause = "";
    private string _action = "";

    private readonly NonconformanceDto? _template;
    private readonly string _deviceName = "";
    private readonly bool _requireCloseFields;

    public ObservableCollection<DeviceOption> AvailableDevices { get; } = [];

    /// <summary>基础字段（设备/缺陷/严重度/数量/批次/SN/描述）是否可编辑：关闭模式下只读。</summary>
    public bool IsEditable => !_requireCloseFields;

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

    public NonconformanceDialog(
        NonconformanceDto? template,
        IReadOnlyList<(string Id, string Name)> devices,
        bool requireCloseFields = false)
    {
        InitializeComponent();
        DataContext = this;
        _template = template;
        _requireCloseFields = requireCloseFields;

        foreach (var (id, name) in devices)
            AvailableDevices.Add(new DeviceOption { Id = id, Name = name });

        if (template is not null)
        {
            Title = requireCloseFields
                ? Strings.Qm_CloseNcr
                : template.Id > 0 ? Strings.Qm_EditNcr : Strings.Qm_NewNcr;
            _selectedDeviceId = template.DeviceId;
            _deviceName = template.DeviceName;
            _defectName = template.DefectName;
            _selectedSeverity = template.Severity;
            _qtyText = Math.Max(1, template.Qty).ToString();
            _selectedDisposition = template.Disposition;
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
    public string BatchNo { get => _batchNo; set => SetField(ref _batchNo, value); }
    public string Sn { get => _sn; set => SetField(ref _sn, value); }
    public string OwnerName { get => _owner; set => SetField(ref _owner, value); }
    public string Description { get => _description; set => SetField(ref _description, value); }
    public string RootCause { get => _rootCause; set => SetField(ref _rootCause, value); }
    public string Action { get => _action; set => SetField(ref _action, value); }

    /// <summary>用户确认后的不良处置单 DTO；仅 ShowDialog 返回 true 时有效。</summary>
    public NonconformanceDto? Result { get; private set; }

    /// <summary>来源检验单追溯信息（仅当 NCR 关联了检验单时显示）。</summary>
    public string SourceInspectionText => _template?.InspectionId is { } id
        ? string.Format(Strings.Qm_NcrSourceInspection, id)
        : "";

    public string SourceItemText => string.IsNullOrWhiteSpace(_template?.ItemName)
        ? ""
        : $"{Strings.Qm_ItemName} · {_template!.ItemName}";

    public Visibility SourceInspectionVisibility => _template?.InspectionId is not null
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility SourceItemVisibility => string.IsNullOrWhiteSpace(_template?.ItemName)
        ? Visibility.Collapsed
        : Visibility.Visible;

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
        // 关闭前置校验（与仓储关闭校验同口径）：处置方式非待定 + 原因分析/纠正措施/负责人必填。
        if (_requireCloseFields && !IsCloseReady(SelectedDisposition, OwnerName, RootCause, Action))
        {
            ShowError(Strings.Qm_ValidationCloseNcr);
            return;
        }

        var deviceName = AvailableDevices.FirstOrDefault(d => d.Id == SelectedDeviceId)?.Name ?? _deviceName;
        // 状态只经"开始处理 / 关闭"命令流转：编辑模式保持原状态，关闭模式固定 Closed。
        var status = _requireCloseFields
            ? NonconformanceStatus.Closed
            : _template?.Status ?? NonconformanceStatus.Open;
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
            Status = status,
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

    /// <summary>NCR 关闭前置条件（与仓储 EnsureClosable 同口径）：处置非待定且原因分析/纠正措施/负责人必填。</summary>
    internal static bool IsCloseReady(
        NonconformanceDisposition disposition,
        string? owner,
        string? rootCause,
        string? action)
        => disposition != NonconformanceDisposition.Pending
           && !string.IsNullOrWhiteSpace(owner)
           && !string.IsNullOrWhiteSpace(rootCause)
           && !string.IsNullOrWhiteSpace(action);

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
        OnPropertyChanged(name);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
