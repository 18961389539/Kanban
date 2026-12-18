using System.Windows.Controls;

namespace MainAPP.Views;

/// <summary>质量体系页（概览 / 质量检验单 / 不良处置单）。DataContext 由导航模块设置为 QualityViewModel。</summary>
public partial class QualityView : UserControl
{
    public QualityView()
    {
        InitializeComponent();
    }
}
