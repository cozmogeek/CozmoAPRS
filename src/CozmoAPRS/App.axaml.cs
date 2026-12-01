using System.Reflection;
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
        // AvaloniaXamlLoader.Load(this) is a throwing stub unless CompileAvaloniaXaml rewrites
        // the call site. Invoke the XAMLIL trampoline directly when present so App still loads
        // if weaving of Load(this) was skipped but XAML compilation ran.
        var trampoline = typeof(App).GetMethod(
            "!XamlIlPopulateTrampoline",
            BindingFlags.Static | BindingFlags.NonPublic);

        if (trampoline is not null)
        {
            trampoline.Invoke(null, [this]);
            return;
        }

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
