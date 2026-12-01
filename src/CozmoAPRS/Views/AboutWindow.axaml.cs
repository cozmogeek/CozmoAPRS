using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using CozmoAPRS.Protocol;

namespace CozmoAPRS.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        AppTitleText.Text = "CozmoAPRS by KM7DOS";
        VersionText.Text = version is null
            ? "Version unknown"
            : $"Version {version.Major}.{version.Minor}.{version.Build}";
        SymbolsLinkButton.Content = AprsSymbolCatalog.SymbolsSourceUrl;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnSymbolsLinkClick(object? sender, RoutedEventArgs e) =>
        await AprsFiBrowser.OpenAsync(this, AprsSymbolCatalog.SymbolsSourceUrl);
}
