namespace CozmoAPRS.Services;

/// <summary>Simple composition root for the v1 scaffold (no DI container required).</summary>
public sealed class AppServices : IAsyncDisposable
{
    public SettingsService Settings { get; }
    public IKissTncService Tnc { get; }
    public IAprsIsService AprsIs { get; }
    public MessageService Messages { get; }

    public AppServices()
    {
        Settings = new SettingsService();
        Tnc = new KissTncService(Settings);
        AprsIs = new AprsIsService(Settings);
        Messages = new MessageService(Settings, Tnc, AprsIs);
    }

    /// <summary>Test / custom composition (pre-built messaging stack).</summary>
    public AppServices(
        SettingsService settings,
        IKissTncService tnc,
        IAprsIsService aprsIs,
        MessageService messages)
    {
        Settings = settings;
        Tnc = tnc;
        AprsIs = aprsIs;
        Messages = messages;
    }

    public async Task StartAsync()
    {
        Messages.AppendSessionStarted();

        if (Settings.Current.Tnc.AutoReconnect)
        {
            Tnc.BeginConnecting();
            _ = Tnc.ConnectAsync();
        }

        if (Settings.Current.AprsIs.ConnectAutomatically)
            _ = AprsIs.ConnectAsync();

        await Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        try { Messages.SaveToDisk(); } catch { /* ignore flush errors on shutdown */ }
        await Tnc.DisposeAsync().ConfigureAwait(false);
        await AprsIs.DisposeAsync().ConfigureAwait(false);
    }
}
