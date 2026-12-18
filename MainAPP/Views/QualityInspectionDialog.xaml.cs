using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using MainAPP.Resources;

namespace MainAPP.Views;

/// <summary>检验类型下拉项（枚举值 + 本地化名称）。</summary>
public sealed record QualityEnumOption<T>(T Value, string Label) where T : struct, Enum;

/// <summary>检验单编辑对话框（新增 / 编辑）：头信息 + 检验项表格（测量值以逗号分隔文本录入）。</summary>
public partial class QualityInspectionDialog : Window, INotifyPropertyChanged
{
    private string _inspectionNo = "";
    private QualityInspectionType _selectedType = QualityInspectionType.IPQC;
    private string? _selectedDeviceId;
    private string _productCode = "";
    private string _batchNo = "";
    private string _sn = "";
    private string _inspector = "";
    private string _remark = "";
    private QualityItemRow? _selectedItem;

    private readonly QualityInspectionDto? _template;
    private readonly string _deviceName = "";

    public ObservableCollection<DeviceOption> AvailableDevices { get; } = [];

    public IReadOnlyList<QualityEnumOption<QualityInspectionType>> TypeOptions { get; } =
    [
        new(QualityInspectionType.IQC, Strings.Qm_Type_IQC),
        new(QualityInspectionType.IPQC, Strings.Qm_Type_IPQC),
        new(QualityInspectionType.FQC, Strings.Qm_Type_FQC),
        new(QualityInspectionType.OQC, Strings.Qm_Type_OQC),
        new(QualityInspectionType.FirstArticle, Strings.Qm_Type_FirstArticle),
    ];

    public ObservableCollection<QualityItemRow> Items { get; } = [];

    public QualityInspectionDialog(QualityInspectionDto? template, IReadOnlyList<(string Id, string Name)> devices)
    {
        InitializeComponent();
        DataContext = this;
        _template = template;

        foreach (var (id, name) in devices)
            AvailableDevices.Add(new DeviceOption { Id = id, Name = name });

        if (template is not null)
        {
            Title = template.Id > 0 ? Strings.Qm_EditInspection : Strings.Qm_NewInspection;
            _inspectionNo = template.InspectionNo;
            _selectedType = template.Type;
            _selectedDeviceId = template.DeviceId;
            _deviceName = template.DeviceName;
            _productCode = template.ProductCode;
            _batchNo = template.BatchNo ?? "";
            _sn = template.Sn ?? "";
            _inspector = template.Inspector;
            _remark = template.Remark ?? "";
            foreach (var item in template.Items)
            {
                Items.Add(new QualityItemRow
                {
                    ItemName = item.ItemName,
                    Unit = item.Unit,
                    NominalText = FormatNullable(item.Nominal),
                    LowerLimitText = FormatNullable(item.LowerLimit),
                    UpperLimitText = FormatNullable(item.UpperLimit),
                    MeasurementsText = string.Join(", ", item.Measurements.Select(v => v.ToString("0.####", CultureInfo.InvariantCulture))),
                    RemarkText = item.Remark ?? "",
                });
            }
        }
        else
        {
            Title = Strings.Qm_NewInspection;
        }

        if (Items.Count == 0)
            Items.Add(new QualityItemRow());

        if (string.IsNullOrWhiteSpace(_selectedDeviceId) && AvailableDevices.Count > 0)
            _selectedDeviceId = AvailableDevices[0].Id;
    }

    public string InspectionNo { get => _inspectionNo; set => SetField(ref _inspectionNo, value); }
    public QualityInspectionType SelectedType { get => _selectedType; set => SetField(ref _selectedType, value); }
    public string? SelectedDeviceId { get => _selectedDeviceId; set => SetField(ref _selectedDeviceId, value); }
    public string ProductCode { get => _productCode; set => SetField(ref _productCode, value); }
    public string BatchNo { get => _batchNo; set => SetField(ref _batchNo, value); }
    public string Sn { get => _sn; set => SetField(ref _sn, value); }
    public string Inspector { get => _inspector; set => SetField(ref _inspector, value); }
    public string Remark { get => _remark; set => SetField(ref _remark, value); }
    public QualityItemRow? SelectedItem { get => _selectedItem; set => SetField(ref _selectedItem, value); }

    /// <summary>用户确认后的检验单 DTO；仅 ShowDialog 返回 true 时有效。</summary>
    public QualityInspectionDto? Result { get; private set; }

    private void AddItem_Click(object sender, RoutedEventArgs e)
    {
        var row = new QualityItemRow();
        Items.Add(row);
        SelectedItem = row;
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedItem is not null)
            Items.Remove(SelectedItem);
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        // 提交前结束单元格编辑，保证正在编辑的文本写回行对象
        ItemsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        ItemsGrid.CommitEdit(DataGridEditingUnit.Row, true);

        if (string.IsNullOrWhiteSpace(SelectedDeviceId))
        {
            ShowError(Strings.Qm_ValidationDevice);
            return;
        }

        var itemDtos = new List<QualityInspectionItemDto>();
        for (var i = 0; i < Items.Count; i++)
        {
            var row = Items[i];
            if (row.IsEmpty) continue;
            if (string.IsNullOrWhiteSpace(row.ItemName))
            {
                ShowError(Strings.Qm_ValidationItemName);
                return;
            }
            if (!row.TryBuildDto(out var dto, out var errorReason))
            {
                ShowError(string.Format(Strings.Qm_ValidationMeasurements, $"{i + 1}: {errorReason}"));
                return;
            }
            itemDtos.Add(dto!);
        }
        if (itemDtos.Count == 0)
        {
            ShowError(Strings.Qm_ValidationItemName);
            return;
        }

        var deviceName = AvailableDevices.FirstOrDefault(d => d.Id == SelectedDeviceId)?.Name ?? _deviceName;
        Result = new QualityInspectionDto
        {
            Id = _template?.Id ?? 0,
            InspectionNo = InspectionNo.Trim(),
            Type = SelectedType,
            DeviceId = SelectedDeviceId!,
            DeviceName = deviceName,
            WorkOrderId = _template?.WorkOrderId,
            ProductCode = ProductCode.Trim(),
            BatchNo = NullIfBlank(BatchNo),
            Sn = NullIfBlank(Sn),
            SampleSize = _template?.SampleSize ?? 0,
            Status = _template?.Status ?? QualityInspectionStatus.Open,
            Inspector = Inspector.Trim(),
            Remark = NullIfBlank(Remark),
            CreatedAt = _template?.CreatedAt ?? default,
            UpdatedAt = _template?.UpdatedAt ?? default,
            ClosedAt = _template?.ClosedAt,
            Items = itemDtos,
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

    private static string FormatNullable(double? value)
        => value.HasValue ? value.Value.ToString("0.####", CultureInfo.InvariantCulture) : "";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value)) return;
        field = value;
        OnPropertyChanged(name);
    }
}

/// <summary>检验项编辑行（测量值与上下限以文本输入，提交时解析校验）。</summary>
public sealed class QualityItemRow : INotifyPropertyChanged
{
    private string _itemName = "";
    private string _unit = "";
    private string _nominalText = "";
    private string _lowerLimitText = "";
    private string _upperLimitText = "";
    private string _measurementsText = "";
    private string _remarkText = "";

    public string ItemName { get => _itemName; set => SetField(ref _itemName, value); }
    public string Unit { get => _unit; set => SetField(ref _unit, value); }
    public string NominalText { get => _nominalText; set => SetField(ref _nominalText, value); }
    public string LowerLimitText { get => _lowerLimitText; set => SetField(ref _lowerLimitText, value); }
    public string UpperLimitText { get => _upperLimitText; set => SetField(ref _upperLimitText, value); }
    public string MeasurementsText { get => _measurementsText; set => SetField(ref _measurementsText, value); }
    public string RemarkText { get => _remarkText; set => SetField(ref _remarkText, value); }

    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(ItemName)
        && string.IsNullOrWhiteSpace(Unit)
        && string.IsNullOrWhiteSpace(NominalText)
        && string.IsNullOrWhiteSpace(LowerLimitText)
        && string.IsNullOrWhiteSpace(UpperLimitText)
        && string.IsNullOrWhiteSpace(MeasurementsText)
        && string.IsNullOrWhiteSpace(RemarkText);

    public bool TryBuildDto(out QualityInspectionItemDto? dto, out string error)
    {
        dto = null;
        error = "";
        if (!TryParseOptional(NominalText, out var nominal, out error)
            || !TryParseOptional(LowerLimitText, out var lower, out error)
            || !TryParseOptional(UpperLimitText, out var upper, out error))
        {
            return false;
        }
        var measurements = new List<double>();
        foreach (var part in MeasurementsText.Split([',', ';', ' ', '\t', '，', '；'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryParseDouble(part, out var value))
            {
                error = part;
                return false;
            }
            measurements.Add(value);
        }
        dto = new QualityInspectionItemDto
        {
            ItemName = ItemName.Trim(),
            Unit = Unit.Trim(),
            Nominal = nominal,
            LowerLimit = lower,
            UpperLimit = upper,
            Measurements = measurements,
            Remark = string.IsNullOrWhiteSpace(RemarkText) ? null : RemarkText.Trim(),
        };
        return true;
    }

    private static bool TryParseOptional(string text, out double? value, out string error)
    {
        value = null;
        error = "";
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (TryParseDouble(text.Trim(), out var parsed))
        {
            value = parsed;
            return true;
        }
        error = text;
        return false;
    }

    private static bool TryParseDouble(string text, out double value)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
           || double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField(ref string field, string value, [CallerMemberName] string? name = null)
    {
        if (field == value) return;
        field = value ?? "";
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
