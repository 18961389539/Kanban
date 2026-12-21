using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Kanban.Collector.Core.Services;
using Kanban.Contracts.Dtos;
using Kanban.Contracts.Enums;
using Kanban.Contracts.Metrics;
using MainAPP.Resources;

namespace MainAPP.Views;

/// <summary>检验类型下拉项（枚举值 + 本地化名称）。</summary>
public sealed record QualityEnumOption<T>(T Value, string Label) where T : struct, Enum;

/// <summary>
/// 检验单编辑对话框（新增 / 编辑）：头信息 + 规格模板 + 抽样方案 + 检验项表格。
/// 录入校验与仓储 <see cref="QualityValidation"/> 同口径（规格限顺序、名义值范围、数量上限、追溯、样本数）。
/// </summary>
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
    private string _sampleSizeText = "";
    private string _lotSizeText = "";
    private string _selectedAql = "2.5";
    private string _acceptanceText = "";
    private string _rejectionText = "";
    private string _templateName = "";
    private QualitySpecTemplateDto? _selectedTemplate;
    private string _statusText = "";
    private QualityItemRow? _selectedItem;

    private readonly QualityInspectionDto? _template;
    private readonly string _deviceName = "";
    private readonly Func<QualitySpecTemplateDto, bool>? _saveTemplate;
    private readonly Func<string, bool>? _deleteTemplate;

    public ObservableCollection<DeviceOption> AvailableDevices { get; } = [];
    public ObservableCollection<QualitySpecTemplateDto> AvailableTemplates { get; } = [];

    public IReadOnlyList<QualityEnumOption<QualityInspectionType>> TypeOptions { get; } =
    [
        new(QualityInspectionType.IQC, Strings.Qm_Type_IQC),
        new(QualityInspectionType.IPQC, Strings.Qm_Type_IPQC),
        new(QualityInspectionType.FQC, Strings.Qm_Type_FQC),
        new(QualityInspectionType.OQC, Strings.Qm_Type_OQC),
        new(QualityInspectionType.FirstArticle, Strings.Qm_Type_FirstArticle),
    ];

    public IReadOnlyList<string> AqlOptions { get; } = ["0.65", "1.0", "1.5", "2.5", "4.0"];

    public ObservableCollection<QualityItemRow> Items { get; } = [];

    public QualityInspectionDialog(
        QualityInspectionDto? template,
        IReadOnlyList<(string Id, string Name)> devices,
        IReadOnlyList<QualitySpecTemplateDto>? templates = null,
        Func<QualitySpecTemplateDto, bool>? saveTemplate = null,
        Func<string, bool>? deleteTemplate = null)
    {
        InitializeComponent();
        DataContext = this;
        _template = template;
        _saveTemplate = saveTemplate;
        _deleteTemplate = deleteTemplate;

        foreach (var (id, name) in devices)
            AvailableDevices.Add(new DeviceOption { Id = id, Name = name });
        if (templates is not null)
        {
            foreach (var t in templates)
                AvailableTemplates.Add(t);
        }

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
            _sampleSizeText = template.SampleSize > 0 ? template.SampleSize.ToString(CultureInfo.InvariantCulture) : "";
            _lotSizeText = template.LotSize?.ToString(CultureInfo.InvariantCulture) ?? "";
            _selectedAql = template.Aql?.ToString("0.###", CultureInfo.InvariantCulture) ?? "2.5";
            _acceptanceText = template.AcceptanceNumber?.ToString(CultureInfo.InvariantCulture) ?? "";
            _rejectionText = template.RejectionNumber?.ToString(CultureInfo.InvariantCulture) ?? "";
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
    public string SampleSizeText { get => _sampleSizeText; set => SetField(ref _sampleSizeText, value); }
    public string LotSizeText { get => _lotSizeText; set => SetField(ref _lotSizeText, value); }
    public string SelectedAql { get => _selectedAql; set => SetField(ref _selectedAql, value); }
    public string AcceptanceText { get => _acceptanceText; set => SetField(ref _acceptanceText, value); }
    public string RejectionText { get => _rejectionText; set => SetField(ref _rejectionText, value); }
    public string TemplateName { get => _templateName; set => SetField(ref _templateName, value); }
    public QualitySpecTemplateDto? SelectedTemplate { get => _selectedTemplate; set => SetField(ref _selectedTemplate, value); }
    public string StatusText { get => _statusText; set => SetField(ref _statusText, value); }
    public QualityItemRow? SelectedItem { get => _selectedItem; set => SetField(ref _selectedItem, value); }

    /// <summary>关联工单号（只读展示；工单模块独立存储，可空）。</summary>
    public string WorkOrderText => _template?.WorkOrderId is { } id
        ? $"#{id}"
        : "";

    /// <summary>用户确认后的检验单 DTO；仅 ShowDialog 返回 true 时有效。</summary>
    public QualityInspectionDto? Result { get; private set; }

    private void AddItem_Click(object sender, RoutedEventArgs e)
    {
        if (Items.Count >= QualityValidation.MaxItems)
        {
            ShowError(string.Format(Strings.Qm_ValidationTooManyItems, QualityValidation.MaxItems));
            return;
        }
        var row = new QualityItemRow();
        Items.Add(row);
        SelectedItem = row;
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedItem is not null)
            Items.Remove(SelectedItem);
    }

    private void LoadTemplate_Click(object sender, RoutedEventArgs e)
    {
        ClearMessages();
        if (SelectedTemplate is not { } template)
        {
            ShowError(Strings.Qm_ValidationTemplateSelect);
            return;
        }
        Items.Clear();
        foreach (var item in template.Items)
        {
            Items.Add(new QualityItemRow
            {
                ItemName = item.ItemName,
                Unit = item.Unit,
                NominalText = FormatNullable(item.Nominal),
                LowerLimitText = FormatNullable(item.LowerLimit),
                UpperLimitText = FormatNullable(item.UpperLimit),
                RemarkText = item.Remark ?? "",
            });
        }
        if (Items.Count == 0)
            Items.Add(new QualityItemRow());
        TemplateName = template.Name;
        SetStatus(string.Format(Strings.Qm_TemplateLoaded, template.Name));
    }

    private void SaveTemplate_Click(object sender, RoutedEventArgs e)
    {
        ClearMessages();
        var name = TemplateName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowError(Strings.Qm_TemplateNameRequired);
            return;
        }
        ItemsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        ItemsGrid.CommitEdit(DataGridEditingUnit.Row, true);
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
                ShowError(string.Format(Strings.Qm_ValidationItemRow, i + 1, errorReason));
                return;
            }
            itemDtos.Add(dto! with { Measurements = [] });
        }
        if (itemDtos.Count == 0)
        {
            ShowError(Strings.Qm_TemplateNoItems);
            return;
        }

        var template = new QualitySpecTemplateDto { Name = name, Items = itemDtos };
        if (_saveTemplate is null || !_saveTemplate(template))
        {
            ShowError(Strings.Qm_TemplateSaveFailed);
            return;
        }
        ReplaceTemplate(template);
        TemplateName = name;
        SetStatus(string.Format(Strings.Qm_TemplateSaved, name));
    }

    private void DeleteTemplate_Click(object sender, RoutedEventArgs e)
    {
        ClearMessages();
        var name = SelectedTemplate?.Name ?? TemplateName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowError(Strings.Qm_TemplateNameRequired);
            return;
        }
        if (_deleteTemplate is null || !_deleteTemplate(name))
        {
            ShowError(Strings.Qm_TemplateNotFound);
            return;
        }
        var existing = AvailableTemplates.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            AvailableTemplates.Remove(existing);
        SelectedTemplate = null;
        TemplateName = "";
        SetStatus(string.Format(Strings.Qm_TemplateDeleted, name));
    }

    private void ReplaceTemplate(QualitySpecTemplateDto template)
    {
        var index = -1;
        for (var i = 0; i < AvailableTemplates.Count; i++)
        {
            if (string.Equals(AvailableTemplates[i].Name, template.Name, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }
        if (index >= 0)
            AvailableTemplates[index] = template;
        else
            AvailableTemplates.Add(template);
        SelectedTemplate = template;
    }

    private void CalculateSampling_Click(object sender, RoutedEventArgs e)
    {
        ClearMessages();
        if (!int.TryParse(LotSizeText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var lotSize)
            || lotSize <= 0 || lotSize > QualityValidation.MaxLotSize)
        {
            ShowError(Strings.Qm_SamplingInvalidLot);
            return;
        }
        if (!TryParseAql(SelectedAql, out var aql))
        {
            ShowError(Strings.Qm_ValidationAql);
            return;
        }
        var plan = SamplingPlanCalculator.Calculate(lotSize, aql!.Value);
        SampleSizeText = plan.SampleSize.ToString(CultureInfo.InvariantCulture);
        AcceptanceText = plan.AcceptanceNumber.ToString(CultureInfo.InvariantCulture);
        RejectionText = plan.RejectionNumber.ToString(CultureInfo.InvariantCulture);
        SetStatus(string.Format(Strings.Qm_SamplingApplied, plan.SampleSize, plan.AcceptanceNumber, plan.RejectionNumber));
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        ClearMessages();
        // 提交前结束单元格编辑，保证正在编辑的文本写回行对象
        ItemsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        ItemsGrid.CommitEdit(DataGridEditingUnit.Row, true);

        if (string.IsNullOrWhiteSpace(SelectedDeviceId))
        {
            ShowError(Strings.Qm_ValidationDevice);
            return;
        }

        // 追溯：FQC/OQC 必须能追溯到批次或单件 SN。
        if (SelectedType is QualityInspectionType.FQC or QualityInspectionType.OQC
            && string.IsNullOrWhiteSpace(BatchNo)
            && string.IsNullOrWhiteSpace(Sn))
        {
            ShowError(Strings.Qm_ValidationFqcOqcTraceability);
            return;
        }

        // 样本数（留空表示自动取各检验项最大测量数）。
        var sampleSize = 0;
        if (!string.IsNullOrWhiteSpace(SampleSizeText))
        {
            if (!int.TryParse(SampleSizeText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out sampleSize)
                || sampleSize <= 0 || sampleSize > QualityValidation.MaxSampleSize)
            {
                ShowError(Strings.Qm_ValidationSampleSize);
                return;
            }
        }

        int? lotSize = null;
        if (!string.IsNullOrWhiteSpace(LotSizeText))
        {
            if (!int.TryParse(LotSizeText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLot)
                || parsedLot <= 0 || parsedLot > QualityValidation.MaxLotSize)
            {
                ShowError(Strings.Qm_ValidationLotSize);
                return;
            }
            lotSize = parsedLot;
        }

        double? aql = null;
        if (!string.IsNullOrWhiteSpace(SelectedAql))
        {
            if (!TryParseAql(SelectedAql, out aql))
            {
                ShowError(Strings.Qm_ValidationAql);
                return;
            }
        }

        int? acceptance = null;
        int? rejection = null;
        if (!string.IsNullOrWhiteSpace(AcceptanceText) || !string.IsNullOrWhiteSpace(RejectionText))
        {
            if (!int.TryParse(AcceptanceText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ac)
                || !int.TryParse(RejectionText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var re)
                || ac < 0 || re < 0 || re != ac + 1)
            {
                ShowError(Strings.Qm_ValidationAcRe);
                return;
            }
            acceptance = ac;
            rejection = re;
        }

        if (Items.Count > QualityValidation.MaxItems)
        {
            ShowError(string.Format(Strings.Qm_ValidationTooManyItems, QualityValidation.MaxItems));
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
                ShowError(string.Format(Strings.Qm_ValidationItemRow, i + 1, errorReason));
                return;
            }
            itemDtos.Add(dto!);
        }
        if (itemDtos.Count == 0)
        {
            ShowError(Strings.Qm_ValidationItemName);
            return;
        }

        var maxMeasurements = itemDtos.Max(x => x.Measurements.Count);
        if (sampleSize > 0 && maxMeasurements > 0 && sampleSize < maxMeasurements)
        {
            ShowError(Strings.Qm_ValidationSampleSizeLessThanMeasurements);
            return;
        }
        if (sampleSize > 0 && lotSize is { } lot && sampleSize > lot)
        {
            ShowError(Strings.Qm_ValidationSampleSizeExceedsLot);
            return;
        }
        var effectiveSampleSize = sampleSize > 0 ? sampleSize : maxMeasurements;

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
            SampleSize = effectiveSampleSize,
            LotSize = lotSize,
            Aql = aql,
            AcceptanceNumber = acceptance,
            RejectionNumber = rejection,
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

    internal static bool TryParseAql(string? text, out double? aql)
    {
        aql = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            || !double.IsFinite(parsed) || parsed <= 0 || parsed >= 100)
            return false;
        aql = parsed;
        return true;
    }

    private void ShowError(string message)
    {
        StatusText = "";
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void SetStatus(string message)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        StatusText = message;
    }

    private void ClearMessages()
    {
        ErrorText.Visibility = Visibility.Collapsed;
        StatusText = "";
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
        if (lower.HasValue && upper.HasValue && lower.Value >= upper.Value)
        {
            error = Strings.Qm_ValidationLowerUpper;
            return false;
        }
        if (nominal.HasValue
            && ((lower.HasValue && nominal.Value < lower.Value) || (upper.HasValue && nominal.Value > upper.Value)))
        {
            error = Strings.Qm_ValidationNominalRange;
            return false;
        }

        var measurements = new List<double>();
        foreach (var part in MeasurementsText.Split([',', ';', ' ', '\t', '，', '；'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryParseDouble(part, out var value) || !double.IsFinite(value))
            {
                error = part;
                return false;
            }
            measurements.Add(value);
        }
        if (measurements.Count > QualityValidation.MaxMeasurementsPerItem)
        {
            error = string.Format(Strings.Qm_ValidationTooManyMeasurements, QualityValidation.MaxMeasurementsPerItem);
            return false;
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
        if (TryParseDouble(text.Trim(), out var parsed) && double.IsFinite(parsed))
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
