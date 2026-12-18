namespace CozmoAPRS.Models.Settings;

public enum TncMode
{
    NetworkKiss,
    SerialKiss,
    /// <summary>Bluetooth Classic SPP or BLE GATT KISS.</summary>
    BluetoothKiss
}

public enum SerialParityOption
{
    None,
    Odd,
    Even,
    Mark,
    Space
}

public enum SerialFlowControlOption
{
    Hardware,
    XonXoff,
    XonXoffAndHardware,
    None
}

public enum EolCharOption
{
    CR,
    LF
}

/// <summary>Bluetooth link used when <see cref="TncMode.BluetoothKiss"/> is selected.</summary>
public enum BluetoothLinkKind
{
    /// <summary>Classic RFCOMM / SPP byte stream.</summary>
    ClassicSpp,

    /// <summary>BLE GATT KISS (Mobilinkd BLE-KISS, Radtel FFE0, Nordic UART, …).</summary>
    BleGatt,

    /// <summary>
    /// Try Classic SPP first, then BLE GATT. Preferred for Ferrite/Radtel dual-mode modules
    /// (Ferrite docs: plain Bluetooth serial for KISS apps).
    /// </summary>
    Auto
}

public sealed class TncSettings
{
    public TncMode Mode { get; set; } = TncMode.NetworkKiss;

    // Network KISS
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 8100;
    public int KissTxPort { get; set; }
    public bool AutoReconnect { get; set; } = true;

    /// <summary>Seconds to wait before auto-reconnect after a drop or failed connect (default 5).</summary>
    public int ReconnectDelaySeconds { get; set; } = 5;

    /// <summary>
    /// When true, write verbose Bluetooth/TNC diagnostics to the Log (probes, TX byte details, tips).
    /// Default off — normal connect / errors still log. TX OK is debug-only.
    /// </summary>
    public bool DebugLogging { get; set; }

    // Serial KISS
    public string ComPort { get; set; } = string.Empty;
    public int BaudRate { get; set; } = 9600;
    public int DataBits { get; set; } = 8;
    public SerialParityOption Parity { get; set; } = SerialParityOption.None;
    public int StopBits { get; set; } = 1;
    public SerialFlowControlOption FlowControl { get; set; } = SerialFlowControlOption.Hardware;
    public int RfSpeed { get; set; } = 1200;
    public EolCharOption EolChar { get; set; } = EolCharOption.CR;

    // Bluetooth Classic SPP / RFCOMM or BLE GATT KISS
    /// <summary>Bluetooth device address (e.g. <c>AA:BB:CC:DD:EE:FF</c>).</summary>
    public string BluetoothAddress { get; set; } = string.Empty;

    /// <summary>Friendly name for UI (optional; address is authoritative).</summary>
    public string BluetoothDeviceName { get; set; } = string.Empty;

    /// <summary>Classic SPP vs BLE GATT — set when the user picks a device.</summary>
    public BluetoothLinkKind BluetoothLink { get; set; } = BluetoothLinkKind.ClassicSpp;

    public static IReadOnlyList<int> CommonBaudRates { get; } =
        [1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200];

    public static IReadOnlyList<int> RfSpeeds { get; } = [1200, 9600];
}
