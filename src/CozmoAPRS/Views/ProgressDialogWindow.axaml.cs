using Avalonia.Controls;

namespace CozmoAPRS.Views;

public partial class ProgressDialogWindow : Window
{
    public ProgressDialogWindow()
        : this("Working…", "Please wait.")
    {
    }

    public ProgressDialogWindow(string title, string message)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        BodyText.Text = message;
    }
}
