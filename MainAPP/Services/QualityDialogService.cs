using Kanban.Contracts.Dtos;
using MainAPP.Views;

namespace MainAPP.Services;

/// <summary>
/// 质量体系对话框服务抽象：ViewModel 通过本接口打开检验单/不良处置单编辑器，便于测试替身。
/// </summary>
public interface IQualityDialogService
{
    /// <summary>打开检验单编辑对话框（template 为 null 时新增）。用户取消返回 null。</summary>
    QualityInspectionDto? ShowInspectionEditor(
        QualityInspectionDto? template,
        IReadOnlyList<(string Id, string Name)> devices);

    /// <summary>打开不良处置单编辑对话框（template 为 null 时新增）。用户取消返回 null。</summary>
    NonconformanceDto? ShowNonconformanceEditor(
        NonconformanceDto? template,
        IReadOnlyList<(string Id, string Name)> devices);

    /// <summary>
    /// 打开不良处置单"关闭"对话框：基础字段只读，要求填写处置方式（非待定）、原因分析、
    /// 纠正措施与负责人；确认返回 Status=Closed 的 DTO，用户取消返回 null。
    /// </summary>
    NonconformanceDto? ShowNcrCloseEditor(
        NonconformanceDto template,
        IReadOnlyList<(string Id, string Name)> devices);

    /// <summary>打开只读 SPC I-MR 控制图对话框（展示判异点）。</summary>
    void ShowSpcChart(QualitySpcChartResponse data);
}

/// <summary>基于 WPF 模态窗口的对话框服务实现。</summary>
public sealed class QualityDialogService : IQualityDialogService
{
    private readonly QualitySpecTemplateStore? _templateStore;

    public QualityDialogService(QualitySpecTemplateStore? templateStore = null)
    {
        _templateStore = templateStore;
    }

    public QualityInspectionDto? ShowInspectionEditor(
        QualityInspectionDto? template,
        IReadOnlyList<(string Id, string Name)> devices)
    {
        var templates = _templateStore?.GetAll() ?? [];
        var window = new QualityInspectionDialog(
            template,
            devices,
            templates,
            _templateStore is null ? null : t => _templateStore.Upsert(t),
            _templateStore is null ? null : name => _templateStore.Delete(name));
        if (System.Windows.Application.Current?.MainWindow is System.Windows.Window owner)
            window.Owner = owner;
        return window.ShowDialog() == true ? window.Result : null;
    }

    public NonconformanceDto? ShowNonconformanceEditor(
        NonconformanceDto? template,
        IReadOnlyList<(string Id, string Name)> devices)
    {
        var window = new NonconformanceDialog(template, devices);
        if (System.Windows.Application.Current?.MainWindow is System.Windows.Window owner)
            window.Owner = owner;
        return window.ShowDialog() == true ? window.Result : null;
    }

    public NonconformanceDto? ShowNcrCloseEditor(
        NonconformanceDto template,
        IReadOnlyList<(string Id, string Name)> devices)
    {
        var window = new NonconformanceDialog(
            template with { Status = Kanban.Contracts.Enums.NonconformanceStatus.Closed },
            devices,
            requireCloseFields: true);
        if (System.Windows.Application.Current?.MainWindow is System.Windows.Window owner)
            window.Owner = owner;
        return window.ShowDialog() == true ? window.Result : null;
    }

    public void ShowSpcChart(QualitySpcChartResponse data)
    {
        var window = new SpcChartDialog(data);
        if (System.Windows.Application.Current?.MainWindow is System.Windows.Window owner)
            window.Owner = owner;
        window.ShowDialog();
    }
}
