using Avalonia.Controls;
using Avalonia.Interactivity;
using CozmoAPRS.ViewModels;

namespace CozmoAPRS.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void OnExitClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnTreeDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var call = vm.SelectedNode?.Callsign;
        if (string.IsNullOrWhiteSpace(call))
            return;

        await vm.OpenMessageForCallsignCommand.ExecuteAsync(this);
    }
}
