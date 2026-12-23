using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MainAPP.Services;
using MainAPP.ViewModels;

namespace MainAPP.Views;

public partial class ShiftReportView : UserControl
{
    public ShiftReportView(ShiftReportViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void OnTypeChipClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag }
            && int.TryParse(tag, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            && DataContext is ShiftReportViewModel vm)
        {
            vm.SelectedType = (AssistantReportType)index;
        }
    }
}
