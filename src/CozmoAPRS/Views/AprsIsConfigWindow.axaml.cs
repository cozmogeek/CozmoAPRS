using Avalonia.Controls;
using Avalonia.Interactivity;
using CozmoAPRS.ViewModels;

namespace CozmoAPRS.Views;

public partial class AprsIsConfigWindow : Window
{
    public AprsIsConfigWindow()
    {
        InitializeComponent();
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is AprsIsConfigViewModel vm && vm.TryApply(out _))
            Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
