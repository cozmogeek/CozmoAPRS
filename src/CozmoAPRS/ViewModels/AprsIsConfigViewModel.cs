using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;
using CozmoAPRS.Services;

namespace CozmoAPRS.ViewModels;

public partial class AprsIsConfigViewModel : ViewModelBase
{
    private readonly SettingsService _settings;

    [ObservableProperty]
    private bool _enableRfToIgate = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubmitModeDirectOnly))]
    [NotifyPropertyChangedFor(nameof(SubmitModeAll))]
    [NotifyPropertyChangedFor(nameof(SubmitModeDirectOrListedDigis))]
    [NotifyPropertyChangedFor(nameof(AllowedDigipeatersEnabled))]
    private IgateSubmitMode _igateSubmitMode = IgateSubmitMode.DirectOrListedDigis;

    [ObservableProperty]
    private string _allowedIgateDigipeaters = IgateSubmitPolicy.DefaultAllowedDigipeaters;

    [ObservableProperty]
    private string _passcode = string.Empty;

    [ObservableProperty]
    private string _selectedServer = "noam.aprs2.net";

    [ObservableProperty]
    private int _serverPort = 14580;

    [ObservableProperty]
    private bool _connectAutomatically = true;

    [ObservableProperty]
    private bool _logDebugToHistory;

    [ObservableProperty]
    private string? _validationError;

    public ObservableCollection<string> Servers { get; } = [];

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

    private void LoadFrom(AprsIsSettings cfg)
    {
        EnableRfToIgate = cfg.EnableRfToIgate;
        IgateSubmitMode = cfg.IgateSubmitMode;
        AllowedIgateDigipeaters = string.IsNullOrWhiteSpace(cfg.AllowedIgateDigipeaters)
            ? IgateSubmitPolicy.DefaultAllowedDigipeaters
            : cfg.AllowedIgateDigipeaters;
        Passcode = cfg.Passcode;
        SelectedServer = cfg.SelectedServer;
        ServerPort = cfg.ServerPort;
        ConnectAutomatically = cfg.ConnectAutomatically;
        LogDebugToHistory = cfg.LogDebugToHistory;
        Servers.Clear();
        foreach (var s in cfg.Servers)
            Servers.Add(s);
    }

    public bool TryApply(out string? error)
    {
        ValidationError = null;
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
            error = "Enter at least one digipeater callsign (comma-separated), e.g. RS0ISS,DP0SNX.";
            ValidationError = error;
            return false;
        }

        var cfg = _settings.Current.AprsIs;
        cfg.EnableRfToIgate = EnableRfToIgate;
        cfg.IgateSubmitMode = IgateSubmitMode;
        cfg.AllowedIgateDigipeaters = string.IsNullOrWhiteSpace(AllowedIgateDigipeaters)
            ? IgateSubmitPolicy.DefaultAllowedDigipeaters
            : AllowedIgateDigipeaters.Trim();
        cfg.Passcode = Passcode.Trim();
        cfg.SelectedServer = SelectedServer;
        cfg.ServerPort = ServerPort;
        cfg.ConnectAutomatically = ConnectAutomatically;
        cfg.LogDebugToHistory = LogDebugToHistory;
        cfg.Servers = new ObservableCollection<string>(Servers);
        _settings.Save();
        error = null;
        return true;
    }
}
