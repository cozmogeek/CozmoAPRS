using Avalonia.Controls;
using Avalonia.Interactivity;

namespace CozmoAPRS.Views;

public partial class CleanupWindow : Window
{
    public CleanupWindow()
    {
        InitializeComponent();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
