namespace CozmoAPRS.Services.Tnc;

/// <summary>One paired/discovered Bluetooth Classic device for the TNC picker.</summary>
public sealed class BluetoothDeviceInfo
{
    public required string Address { get; init; }
    public required string Name { get; init; }
    public bool IsPaired { get; init; }

    public string DisplayLabel =>
        string.IsNullOrWhiteSpace(Name) || string.Equals(Name, Address, StringComparison.OrdinalIgnoreCase)
            ? Address
            : $"{Name}  ({Address})";

    public override string ToString() => DisplayLabel;
}
