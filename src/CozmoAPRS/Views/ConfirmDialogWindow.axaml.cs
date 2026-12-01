using Avalonia.Controls;
using Avalonia.Interactivity;

namespace CozmoAPRS.Views;

public partial class ConfirmDialogWindow : Window
{
    public ConfirmDialogWindow() : this("Confirm?", "Are you sure?")
    {
    }

    public ConfirmDialogWindow(string title, string body)
    {
        InitializeComponent();
        TitleText.Text = title;
        BodyText.Text = body;
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
