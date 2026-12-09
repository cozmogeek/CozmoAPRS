namespace CozmoAPRS.Services.Tnc;

/// <summary>Lists Bluetooth Classic devices available for KISS SPP/RFCOMM.</summary>
public interface IBluetoothDeviceCatalog
{
    /// <summary>Classic SPP devices (selectable) plus BLE/GATT devices (visible, not selectable).</summary>
    IReadOnlyList<BluetoothDeviceInfo> ListDevices();

    /// <summary>Same as <see cref="ListDevices"/> asynchronously (radio / WinRT enumeration can take seconds).</summary>
    Task<IReadOnlyList<BluetoothDeviceInfo>> ListDevicesAsync(CancellationToken cancellationToken = default);
}
