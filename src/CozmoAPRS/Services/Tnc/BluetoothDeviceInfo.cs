namespace CozmoAPRS.Services.Tnc;

public enum BluetoothTransportKind
{
    /// <summary>Classic RFCOMM / SPP — usable for KISS.</summary>
    ClassicSpp,

    /// <summary>Bluetooth LE / GATT — shown for visibility, not selectable.</summary>
    BleGatt
}

/// <summary>One Bluetooth device for the TNC picker (Classic selectable, BLE greyed).</summary>
public sealed class BluetoothDeviceInfo
{
    public const string BleUnsupportedSuffix = "BLE — not supported";

    public required string Address { get; init; }
    public required string Name { get; init; }
    public bool IsPaired { get; init; }
    public BluetoothTransportKind Transport { get; init; } = BluetoothTransportKind.ClassicSpp;

    public bool IsSelectable => Transport == BluetoothTransportKind.ClassicSpp;

    /// <summary>Dim BLE rows in the picker.</summary>
    public double DisplayOpacity => IsSelectable ? 1.0 : 0.42;

    public string DisplayLabel
    {
        get
        {
            var core = string.IsNullOrWhiteSpace(Name) ||
                       string.Equals(Name, Address, StringComparison.OrdinalIgnoreCase)
                ? Address
                : $"{Name}  ({Address})";

            return Transport == BluetoothTransportKind.BleGatt
                ? $"{core}  — {BleUnsupportedSuffix}"
                : core;
        }
    }

    public override string ToString() => DisplayLabel;
}
