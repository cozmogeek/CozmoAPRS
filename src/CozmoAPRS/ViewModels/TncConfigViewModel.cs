using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Services;

namespace CozmoAPRS.ViewModels;

public partial class TncConfigViewModel : ViewModelBase
{
    private readonly SettingsService _settings;

    [ObservableProperty]
    private TncMode _mode = TncMode.NetworkKiss;

    [ObservableProperty]
    private string _host = "127.0.0.1";

    [ObservableProperty]
    private int _port = 8100;

    [ObservableProperty]
    private int _kissTxPort;

    [ObservableProperty]
    private bool _autoReconnect = true;

    [ObservableProperty]
    private int _reconnectDelaySeconds = 5;

    [ObservableProperty]
    private string _comPort = string.Empty;

    [ObservableProperty]
    private int _baudRate = 9600;

    [ObservableProperty]
    private int _dataBits = 8;

    [ObservableProperty]
    private SerialParityOption _parity = SerialParityOption.None;

    [ObservableProperty]
    private int _stopBits = 1;

    [ObservableProperty]
    private SerialFlowControlOption _flowControl = SerialFlowControlOption.Hardware;

    [ObservableProperty]
    private int _rfSpeed = 1200;

    [ObservableProperty]
    private EolCharOption _eolChar = EolCharOption.CR;

    [ObservableProperty]
    private string? _validationError;

    public ObservableCollection<int> BaudRates { get; } = new(TncSettings.CommonBaudRates);
    public ObservableCollection<int> RfSpeeds { get; } = new(TncSettings.RfSpeeds);
    public Array ParityOptions { get; } = Enum.GetValues(typeof(SerialParityOption));
    public Array FlowControlOptions { get; } = Enum.GetValues(typeof(SerialFlowControlOption));
    public Array EolOptions { get; } = Enum.GetValues(typeof(EolCharOption));
    public Array ModeOptions { get; } = Enum.GetValues(typeof(TncMode));

    public bool IsNetworkMode => Mode == TncMode.NetworkKiss;
    public bool IsSerialMode => Mode == TncMode.SerialKiss;

    public TncConfigViewModel(SettingsService settings)
    {
        _settings = settings;
        LoadFrom(settings.Current.Tnc);
    }

    partial void OnModeChanged(TncMode value)
    {
        OnPropertyChanged(nameof(IsNetworkMode));
        OnPropertyChanged(nameof(IsSerialMode));
    }

    private void LoadFrom(TncSettings tnc)
    {
        Mode = tnc.Mode;
        Host = tnc.Host;
        Port = tnc.Port;
        KissTxPort = tnc.KissTxPort;
        AutoReconnect = tnc.AutoReconnect;
        ReconnectDelaySeconds = Math.Clamp(tnc.ReconnectDelaySeconds, 0, 3600);
        ComPort = tnc.ComPort;
        BaudRate = tnc.BaudRate;
        DataBits = tnc.DataBits;
        Parity = tnc.Parity;
        StopBits = tnc.StopBits;
        FlowControl = tnc.FlowControl;
        RfSpeed = tnc.RfSpeed;
        EolChar = tnc.EolChar;
    }

    public bool TryApply(out string? error)
    {
        ValidationError = null;
        if (Mode == TncMode.NetworkKiss)
        {
            if (string.IsNullOrWhiteSpace(Host))
            {
                error = "TCP/IP address is required.";
                ValidationError = error;
                return false;
            }

            if (Port is < 1 or > 65535)
            {
                error = "Port must be between 1 and 65535.";
                ValidationError = error;
                return false;
            }
        }
        else if (string.IsNullOrWhiteSpace(ComPort))
        {
            error = "COM port is required for Serial KISS.";
            ValidationError = error;
            return false;
        }

        var tnc = _settings.Current.Tnc;
        tnc.Mode = Mode;
        tnc.Host = Host.Trim();
        tnc.Port = Port;
        tnc.KissTxPort = KissTxPort;
        tnc.AutoReconnect = AutoReconnect;
        tnc.ReconnectDelaySeconds = Math.Clamp(ReconnectDelaySeconds, 0, 3600);
        tnc.ComPort = ComPort.Trim();
        tnc.BaudRate = BaudRate;
        tnc.DataBits = DataBits;
        tnc.Parity = Parity;
        tnc.StopBits = StopBits;
        tnc.FlowControl = FlowControl;
        tnc.RfSpeed = RfSpeed;
        tnc.EolChar = EolChar;
        _settings.Save();
        error = null;
        return true;
    }
}
