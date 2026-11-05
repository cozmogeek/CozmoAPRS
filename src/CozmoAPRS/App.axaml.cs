using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using CozmoAPRS.Views;

namespace CozmoAPRS;

public partial class App : Application
{
    public AppServices? Services { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Services = new AppServices();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainVm = new MainViewModel(Services);
            desktop.MainWindow = new MainWindow
            {
                DataContext = mainVm
            };

            desktop.ShutdownRequested += async (_, _) =>
            {
                if (Services is not null)
                    await Services.DisposeAsync();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
