using InTheHand.Net.Sockets;

namespace CozmoAPRS.Services.Tnc;

/// <summary>
/// Bluetooth Classic device list via InTheHand (RFCOMM/SPP). Prefer paired devices so the
/// Settings picker works without a long inquiry scan.
/// </summary>
public sealed class BluetoothDeviceCatalog : IBluetoothDeviceCatalog
{
    public IReadOnlyList<BluetoothDeviceInfo> ListDevices()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            return [];

        try
        {
            using var client = new BluetoothClient();
            var map = new Dictionary<string, BluetoothDeviceInfo>(StringComparer.OrdinalIgnoreCase);

            foreach (var d in client.PairedDevices)
                TryAdd(map, d, paired: true);

            // Brief discovery helps surface unpaired TNCs; ignore failures (radio off, etc.).
            try
            {
                foreach (var d in client.DiscoverDevices(8))
                    TryAdd(map, d, paired: false);
            }
            catch
            {
                // paired list alone is enough for typical use
            }

            return map.Values
                .OrderByDescending(d => d.IsPaired)
                .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(d => d.Address, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private static void TryAdd(
        IDictionary<string, BluetoothDeviceInfo> map,
        global::InTheHand.Net.Sockets.BluetoothDeviceInfo d,
        bool paired)
    {
        if (d is null)
            return;

        string address;
        try { address = d.DeviceAddress.ToString().ToUpperInvariant(); }
        catch { return; }

        if (string.IsNullOrWhiteSpace(address))
            return;

        var name = string.IsNullOrWhiteSpace(d.DeviceName) ? address : d.DeviceName.Trim();
        if (map.TryGetValue(address, out var existing))
        {
            if (paired && !existing.IsPaired)
            {
                map[address] = new BluetoothDeviceInfo
                {
                    Address = address,
                    Name = name,
                    IsPaired = true
                };
            }
            return;
        }

        map[address] = new BluetoothDeviceInfo
        {
            Address = address,
            Name = name,
            IsPaired = paired || d.Authenticated
        };
    }
}
