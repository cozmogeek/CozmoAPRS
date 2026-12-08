namespace CozmoAPRS.Services.Tnc;

/// <summary>Lists Bluetooth Classic devices available for KISS SPP/RFCOMM.</summary>
public interface IBluetoothDeviceCatalog
{
    /// <summary>Paired (remembered) devices first; may include a short discovery pass.</summary>
    IReadOnlyList<BluetoothDeviceInfo> ListDevices();
}
