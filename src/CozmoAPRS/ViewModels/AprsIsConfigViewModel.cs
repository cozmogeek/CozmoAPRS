using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;
using CozmoAPRS.Services;

namespace CozmoAPRS.ViewModels;

public partial class AprsIsConfigViewModel : ViewModelBase
{
    private readonly SettingsService _settings;
    private Snapshot _original;

    [ObservableProperty]
    private bool _enableRfToIgate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubmitModeDirectOnly))]
    [NotifyPropertyChangedFor(nameof(SubmitModeAll))]
    [NotifyPropertyChangedFor(nameof(SubmitModeDirectOrListedDigis))]
    [NotifyPropertyChangedFor(nameof(AllowedDigipeatersEnabled))]
    private IgateSubmitMode _igateSubmitMode = IgateSubmitMode.DirectOrListedDigis;

    [ObservableProperty]
    private string _allowedIgateDigipeaters = IgateSubmitPolicy.DefaultAllowedDigipeaters;

    [ObservableProperty]
    private string _loginCallsign = string.Empty;

    [ObservableProperty]
    private string _passcode = string.Empty;

    [ObservableProperty]
    private string _selectedServer = "noam.aprs2.net";

    [ObservableProperty]
    private int _serverPort = 14580;

    [ObservableProperty]
    private bool _connectAutomatically = true;

    [ObservableProperty]
    private int _reconnectDelaySeconds = 5;

    [ObservableProperty]
    private bool _logDebugToHistory;

    [ObservableProperty]
    private string? _validationError;

    public ObservableCollection<string> Servers { get; } = [];

    /// <summary>True after a successful OK that wrote different settings to disk.</summary>
    public bool SettingsChanged { get; private set; }

    /// <summary>
    /// True when OK changed server/port/passcode/connect-automatically — caller should
    /// reconnect (or disconnect) APRS-IS. Unrelated toggles (iGate filter, debug log) do not set this.
    /// </summary>
    public bool ConnectionSettingsChanged { get; private set; }

    public bool SubmitModeDirectOnly
    {
        get => IgateSubmitMode == IgateSubmitMode.DirectOnly;
        set
        {
            if (value)
                IgateSubmitMode = IgateSubmitMode.DirectOnly;
        }
    }

    public bool SubmitModeAll
    {
        get => IgateSubmitMode == IgateSubmitMode.All;
        set
        {
            if (value)
                IgateSubmitMode = IgateSubmitMode.All;
        }
    }

    public bool SubmitModeDirectOrListedDigis
    {
        get => IgateSubmitMode == IgateSubmitMode.DirectOrListedDigis;
        set
        {
            if (value)
                IgateSubmitMode = IgateSubmitMode.DirectOrListedDigis;
        }
    }

    public bool AllowedDigipeatersEnabled =>
        EnableRfToIgate && IgateSubmitMode == IgateSubmitMode.DirectOrListedDigis;

    public AprsIsConfigViewModel(SettingsService settings)
    {
        _settings = settings;
        LoadFrom(settings.Current.AprsIs);
    }

    partial void OnEnableRfToIgateChanged(bool value) =>
        OnPropertyChanged(nameof(AllowedDigipeatersEnabled));

    /// <summary>
    /// Fill Passcode from the callsign in APRS Config using the DO3SWW / APRS-IS algorithm.
    /// </summary>
    [RelayCommand]
    private void GeneratePasscode()
    {
        ValidationError = null;
        // Passcode is for the base callsign (APRS Config). Same code works for any
        // LoginCallsign SSID of that call (aprsc verifies against base call).
        var callsign = _settings.Current.Aprs.Callsign;
        if (!AprsPasscode.TryGenerate(callsign, out var code))
        {
            ValidationError = string.IsNullOrWhiteSpace(callsign)
                ? "Set your callsign in APRS Config before generating a passcode."
                : "Callsign must contain only letters, digits, and '-'.";
            return;
        }

        Passcode = code;
    }

    private void LoadFrom(AprsIsSettings cfg)
    {
        EnableRfToIgate = cfg.EnableRfToIgate;
        IgateSubmitMode = cfg.IgateSubmitMode;
        AllowedIgateDigipeaters = string.IsNullOrWhiteSpace(cfg.AllowedIgateDigipeaters)
            ? IgateSubmitPolicy.DefaultAllowedDigipeaters
            : cfg.AllowedIgateDigipeaters;
        // Empty / first-time → show RF base-10 (e.g. KM7DOS-10); custom values stay.
        var storedLogin = cfg.LoginCallsign ?? string.Empty;
        if (string.IsNullOrWhiteSpace(storedLogin))
        {
            var auto = AprsIsSettings.BuildDefaultLoginCallsign(_settings.Current.Aprs.Callsign);
            LoginCallsign = auto;
        }
        else
        {
            LoginCallsign = storedLogin;
        }

        Passcode = cfg.Passcode;
        SelectedServer = cfg.SelectedServer;
        ServerPort = cfg.ServerPort;
        ConnectAutomatically = cfg.ConnectAutomatically;
        ReconnectDelaySeconds = Math.Clamp(cfg.ReconnectDelaySeconds, 0, 3600);
        LogDebugToHistory = cfg.LogDebugToHistory;
        Servers.Clear();
        foreach (var s in cfg.Servers)
            Servers.Add(s);
        _original = CaptureSnapshot();
        SettingsChanged = false;
        ConnectionSettingsChanged = false;
    }

    /// <summary>
    /// Validate and, when values differ from open-time settings, persist them.
    /// Returns true so the dialog can close on OK even when nothing changed (no-op apply).
    /// </summary>
    public bool TryApply(out string? error)
    {
        ValidationError = null;
        SettingsChanged = false;
        ConnectionSettingsChanged = false;

        if (ServerPort is < 1 or > 65535)
        {
            error = "Server port must be numeric between 1 and 65535.";
            ValidationError = error;
            return false;
        }

        if (string.IsNullOrWhiteSpace(SelectedServer))
        {
            error = "Select an APRS-IS server.";
            ValidationError = error;
            return false;
        }

        if (IgateSubmitMode == IgateSubmitMode.DirectOrListedDigis &&
            IgateSubmitPolicy.ParseCallsignList(AllowedIgateDigipeaters).Count == 0)
        {
            error = "Enter at least one digipeater callsign (comma-separated), e.g. RS0ISS,DP0SNX,BJ1SI.";
            ValidationError = error;
            return false;
        }

        if (!string.IsNullOrWhiteSpace(LoginCallsign) &&
            !AprsSettings.IsUsableStationCallsign(LoginCallsign))
        {
            error = "APRS-IS login callsign cannot be blank or N0CALL.";
            ValidationError = error;
            return false;
        }

        if (!string.IsNullOrWhiteSpace(LoginCallsign) &&
            !AprsPasscode.TryGenerate(LoginCallsign, out _))
        {
            error = "APRS-IS login callsign must contain only letters, digits, and '-'.";
            ValidationError = error;
            return false;
        }

        var next = CaptureSnapshot();
        if (next.Equals(_original))
        {
            error = null;
            return true;
        }

        var cfg = _settings.Current.AprsIs;
        cfg.EnableRfToIgate = next.EnableRfToIgate;
        cfg.IgateSubmitMode = next.IgateSubmitMode;
        cfg.AllowedIgateDigipeaters = next.AllowedIgateDigipeaters;
        cfg.LoginCallsign = next.LoginCallsign;
        cfg.Passcode = next.Passcode;
        cfg.SelectedServer = next.SelectedServer;
        cfg.ServerPort = next.ServerPort;
        cfg.ConnectAutomatically = next.ConnectAutomatically;
        cfg.ReconnectDelaySeconds = next.ReconnectDelaySeconds;
        cfg.LogDebugToHistory = next.LogDebugToHistory;
        cfg.Servers = new ObservableCollection<string>(Servers);
        _settings.Save();

        SettingsChanged = true;
        ConnectionSettingsChanged = next.AffectsConnection(_original);
        _original = next;
        error = null;
        return true;
    }

    /// <summary>Current editor values normalized the same way as persist.</summary>
    public Snapshot CaptureSnapshot() => new(
        EnableRfToIgate,
        IgateSubmitMode,
        string.IsNullOrWhiteSpace(AllowedIgateDigipeaters)
            ? IgateSubmitPolicy.DefaultAllowedDigipeaters
            : AllowedIgateDigipeaters.Trim(),
        string.IsNullOrWhiteSpace(LoginCallsign) ? string.Empty : LoginCallsign.Trim().ToUpperInvariant(),
        Passcode.Trim(),
        SelectedServer.Trim(),
        ServerPort,
        ConnectAutomatically,
        Math.Clamp(ReconnectDelaySeconds, 0, 3600),
        LogDebugToHistory,
        string.Join('\n', Servers));

    public readonly record struct Snapshot(
        bool EnableRfToIgate,
        IgateSubmitMode IgateSubmitMode,
        string AllowedIgateDigipeaters,
        string LoginCallsign,
        string Passcode,
        string SelectedServer,
        int ServerPort,
        bool ConnectAutomatically,
        int ReconnectDelaySeconds,
        bool LogDebugToHistory,
        string ServersJoined)
    {
        public bool AffectsConnection(Snapshot other) =>
            !string.Equals(SelectedServer, other.SelectedServer, StringComparison.Ordinal) ||
            ServerPort != other.ServerPort ||
            !string.Equals(Passcode, other.Passcode, StringComparison.Ordinal) ||
            !string.Equals(LoginCallsign, other.LoginCallsign, StringComparison.Ordinal) ||
            ConnectAutomatically != other.ConnectAutomatically;
    }
}
