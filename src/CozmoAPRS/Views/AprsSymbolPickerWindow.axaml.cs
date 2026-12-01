using Avalonia.Controls;
using Avalonia.Interactivity;
using CozmoAPRS.ViewModels;

namespace CozmoAPRS.Views;

public partial class AprsSymbolPickerWindow : Window
{
    public AprsSymbolPickerWindow() : this('/', 'd')
    {
    }

    public AprsSymbolPickerWindow(char initialTable, char initialCode)
    {
        InitializeComponent();
        DataContext = new AprsSymbolPickerViewModel(initialTable, initialCode);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

    private void OnSymbolClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: AprsSymbolPickerItem item })
            return;

        Close(new AprsSymbolSelection(item.Table, item.Code));
    }
}
