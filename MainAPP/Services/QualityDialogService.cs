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
}

/// <summary>基于 WPF 模态窗口的对话框服务实现。</summary>
public sealed class QualityDialogService : IQualityDialogService
{
    public QualityInspectionDto? ShowInspectionEditor(
        QualityInspectionDto? template,
        IReadOnlyList<(string Id, string Name)> devices)
    {
        var window = new QualityInspectionDialog(template, devices);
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
}
