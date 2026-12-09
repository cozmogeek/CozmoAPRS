using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Services;
using CozmoAPRS.Services.Tnc;

namespace CozmoAPRS.ViewModels;

public partial class TncConfigViewModel : ViewModelBase
{
    private readonly SettingsService _settings;
    private readonly IBluetoothDeviceCatalog _bluetoothDevices;
    private bool _suppressBluetoothSelectionSync;
    private bool _loadingSettings;
    private int _bluetoothScanGeneration;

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
    private string _bluetoothAddress = string.Empty;

    [ObservableProperty]
    private string _bluetoothDeviceName = string.Empty;

    [ObservableProperty]
    private BluetoothDeviceInfo? _selectedBluetoothDevice;

    [ObservableProperty]
    private string? _bluetoothStatus;

    [ObservableProperty]
    private bool _isBluetoothScanning;

    [ObservableProperty]
    private string? _validationError;

    public ObservableCollection<int> BaudRates { get; } = new(TncSettings.CommonBaudRates);
    public ObservableCollection<int> RfSpeeds { get; } = new(TncSettings.RfSpeeds);
    public ObservableCollection<BluetoothDeviceInfo> BluetoothDevices { get; } = new();
    public Array ParityOptions { get; } = Enum.GetValues(typeof(SerialParityOption));
    public Array FlowControlOptions { get; } = Enum.GetValues(typeof(SerialFlowControlOption));
    public Array EolOptions { get; } = Enum.GetValues(typeof(EolCharOption));
    public Array ModeOptions { get; } = Enum.GetValues(typeof(TncMode));

    public bool IsNetworkMode => Mode == TncMode.NetworkKiss;
    public bool IsSerialMode => Mode == TncMode.SerialKiss;
    public bool IsBluetoothMode => Mode == TncMode.BluetoothKiss;

    /// <summary>
    /// Raised when a Bluetooth scan should show / hide the modal progress dialog.
    /// View hosts subscribe; ViewModel never creates windows.
    /// </summary>
    public event EventHandler<bool>? BluetoothScanProgressChanged;

    public TncConfigViewModel(SettingsService settings)
        : this(settings, new BluetoothDeviceCatalog())
    {
    }

    public TncConfigViewModel(SettingsService settings, IBluetoothDeviceCatalog bluetoothDevices)
    {
        _settings = settings;
        _bluetoothDevices = bluetoothDevices;
        LoadFrom(settings.Current.Tnc);
        // Do not scan in the ctor — that freezes Avalonia. Window Opened / mode change kick off async refresh.
    }

    partial void OnModeChanged(TncMode value)
    {
        OnPropertyChanged(nameof(IsNetworkMode));
        OnPropertyChanged(nameof(IsSerialMode));
        OnPropertyChanged(nameof(IsBluetoothMode));
        // Skip while LoadFrom assigns Mode — Opened on the window starts the first scan with a progress dialog.
        if (!_loadingSettings &&
            value == TncMode.BluetoothKiss &&
            BluetoothDevices.Count == 0 &&
            !IsBluetoothScanning)
            _ = RefreshBluetoothDevicesAsync();
    }

    partial void OnSelectedBluetoothDeviceChanged(BluetoothDeviceInfo? value)
    {
        if (_suppressBluetoothSelectionSync || value is null)
            return;

        // BLE/GATT rows are visible but not usable for Classic SPP KISS.
        if (!value.IsSelectable)
        {
            _suppressBluetoothSelectionSync = true;
            try
            {
                SelectedBluetoothDevice = BluetoothDevices.FirstOrDefault(d =>
                    d.IsSelectable &&
                    string.Equals(d.Address, BluetoothAddress, StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                _suppressBluetoothSelectionSync = false;
            }

            BluetoothStatus =
                $"“{value.Name}” is BLE/GATT — not supported. Choose a Classic SPP TNC (or paste its address).";
            return;
        }

        BluetoothAddress = value.Address;
        BluetoothDeviceName = value.Name;
    }

    partial void OnBluetoothAddressChanged(string value)
    {
        if (_suppressBluetoothSelectionSync)
            return;

        SyncSelectionFromAddress(value);
    }

    private void LoadFrom(TncSettings tnc)
    {
        _loadingSettings = true;
        try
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
            BluetoothAddress = tnc.BluetoothAddress ?? string.Empty;
            BluetoothDeviceName = tnc.BluetoothDeviceName ?? string.Empty;
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    private bool CanRefreshBluetoothDevices() => !IsBluetoothScanning;

    [RelayCommand(CanExecute = nameof(CanRefreshBluetoothDevices))]
    private async Task RefreshBluetoothDevicesAsync()
    {
        if (IsBluetoothScanning)
            return;

        var generation = ++_bluetoothScanGeneration;
        IsBluetoothScanning = true;
        RefreshBluetoothDevicesCommand.NotifyCanExecuteChanged();
        BluetoothStatus = "Scanning paired / nearby devices…";
        BluetoothScanProgressChanged?.Invoke(this, true);

        // Let the progress dialog paint before radio I/O begins.
        await Task.Yield();

        IReadOnlyList<BluetoothDeviceInfo> listed;
        try
        {
            listed = await _bluetoothDevices.ListDevicesAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            if (generation != _bluetoothScanGeneration)
                return;

            BluetoothStatus = $"Bluetooth scan failed: {ex.Message}";
            FinishScanUi();
            return;
        }

        if (generation != _bluetoothScanGeneration)
            return;

        ApplyBluetoothDeviceList(listed);
        FinishScanUi();
    }

    private void FinishScanUi()
    {
        IsBluetoothScanning = false;
        RefreshBluetoothDevicesCommand.NotifyCanExecuteChanged();
        BluetoothScanProgressChanged?.Invoke(this, false);
    }

    private void ApplyBluetoothDeviceList(IReadOnlyList<BluetoothDeviceInfo> listed)
    {
        var previousAddress = BluetoothAddress;
        _suppressBluetoothSelectionSync = true;
        try
        {
            BluetoothDevices.Clear();
            foreach (var d in listed)
                BluetoothDevices.Add(d);

            // Keep a saved device visible even if the radio scan missed it.
            if (!string.IsNullOrWhiteSpace(previousAddress) &&
                !BluetoothDevices.Any(d =>
                    string.Equals(d.Address, previousAddress, StringComparison.OrdinalIgnoreCase)))
            {
                BluetoothDevices.Insert(0, new BluetoothDeviceInfo
                {
                    Address = previousAddress.Trim().ToUpperInvariant(),
                    Name = string.IsNullOrWhiteSpace(BluetoothDeviceName)
                        ? previousAddress.Trim()
                        : BluetoothDeviceName.Trim(),
                    IsPaired = true
                });
            }

            SyncSelectionFromAddress(previousAddress);
        }
        finally
        {
            _suppressBluetoothSelectionSync = false;
        }

        var classic = BluetoothDevices.Count(d => d.IsSelectable);
        var ble = BluetoothDevices.Count - classic;
        if (BluetoothDevices.Count == 0)
        {
            BluetoothStatus = "No Bluetooth devices found. Pair the TNC in Windows Settings, then Refresh.";
        }
        else if (ble > 0)
        {
            BluetoothStatus =
                $"{classic} Classic SPP device(s), {ble} BLE (greyed — not supported). Select a Classic TNC, or paste its address.";
        }
        else
        {
            BluetoothStatus = $"{classic} Classic SPP device(s). Select one, or paste its address.";
        }
    }

    private void SyncSelectionFromAddress(string? address)
    {
        _suppressBluetoothSelectionSync = true;
        try
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                SelectedBluetoothDevice = null;
                return;
            }

            // Prefer a Classic (selectable) match; never auto-select a BLE row.
            SelectedBluetoothDevice = BluetoothDevices.FirstOrDefault(d =>
                d.IsSelectable &&
                string.Equals(d.Address, address.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _suppressBluetoothSelectionSync = false;
        }
    }

    public bool TryApply(out string? error)
    {
        ValidationError = null;
        if (IsBluetoothScanning)
        {
            error = "Wait for the Bluetooth search to finish.";
            ValidationError = error;
            return false;
        }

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
        else if (Mode == TncMode.SerialKiss)
        {
            if (string.IsNullOrWhiteSpace(ComPort))
            {
                error = "COM port is required for Serial KISS.";
                ValidationError = error;
                return false;
            }
        }
        else if (Mode == TncMode.BluetoothKiss)
        {
            if (string.IsNullOrWhiteSpace(BluetoothAddress))
            {
                error = "Select a Bluetooth TNC or enter its address.";
                ValidationError = error;
                return false;
            }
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
        tnc.BluetoothAddress = BluetoothAddress.Trim().ToUpperInvariant();
        tnc.BluetoothDeviceName = BluetoothDeviceName.Trim();
        _settings.Save();
        error = null;
        return true;
    }
}
