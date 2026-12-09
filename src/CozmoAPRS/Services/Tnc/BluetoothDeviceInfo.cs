using CozmoAPRS.Models.Settings;

namespace CozmoAPRS.Services.Tnc;

/// <summary>One Bluetooth device for the TNC picker (Classic SPP or BLE GATT).</summary>
public sealed class BluetoothDeviceInfo
{
    public const string BleLabelSuffix = "BLE";

    public required string Address { get; init; }
    public required string Name { get; init; }
    public bool IsPaired { get; init; }
    public BluetoothLinkKind Link { get; init; } = BluetoothLinkKind.ClassicSpp;

    public bool IsBle => Link == BluetoothLinkKind.BleGatt;

    public string DisplayLabel
    {
        get
        {
            var core = string.IsNullOrWhiteSpace(Name) ||
                       string.Equals(Name, Address, StringComparison.OrdinalIgnoreCase)
                ? Address
                : $"{Name}  ({Address})";

            return IsBle ? $"{core}  — {BleLabelSuffix}" : core;
        }
    }

    public override string ToString() => DisplayLabel;
}
