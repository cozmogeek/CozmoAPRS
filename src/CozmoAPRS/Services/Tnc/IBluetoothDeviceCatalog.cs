namespace CozmoAPRS.Services.Tnc;

/// <summary>Lists Bluetooth Classic devices available for KISS SPP/RFCOMM.</summary>
public interface IBluetoothDeviceCatalog
{
    /// <summary>Paired (remembered) devices first; may include a short discovery pass.</summary>
    IReadOnlyList<BluetoothDeviceInfo> ListDevices();

    /// <summary>Same as <see cref="ListDevices"/> but off the calling thread (radio inquiry can take seconds).</summary>
    Task<IReadOnlyList<BluetoothDeviceInfo>> ListDevicesAsync(CancellationToken cancellationToken = default);
}
