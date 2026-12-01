using System.Diagnostics;
using Avalonia.Controls;

namespace CozmoAPRS.Views;

internal static class AprsFiBrowser
{
    public static async Task OpenAsync(Control host, string url)
    {
        var uri = new Uri(url);
        var top = TopLevel.GetTopLevel(host);
        if (top is not null)
        {
            await top.Launcher.LaunchUriAsync(uri);
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = uri.AbsoluteUri,
            UseShellExecute = true
        });
    }
}
