using InTheHand.Net.Sockets;

namespace CozmoAPRS.Services.Tnc;

/// <summary>
/// Bluetooth Classic device list for KISS SPP/RFCOMM.
/// On Windows, remembered/paired devices come from the Win32 Bluetooth device cache
/// (no inquiry required). A short discovery pass then adds nearby unpaired devices.
/// </summary>
public sealed class BluetoothDeviceCatalog : IBluetoothDeviceCatalog
{
    public Task<IReadOnlyList<BluetoothDeviceInfo>> ListDevicesAsync(
        CancellationToken cancellationToken = default) =>
        Task.Run(ListDevices, cancellationToken);

    public IReadOnlyList<BluetoothDeviceInfo> ListDevices()
    {
        var map = new Dictionary<string, BluetoothDeviceInfo>(StringComparer.OrdinalIgnoreCase);

        if (OperatingSystem.IsWindows())
            AddWindowsKnownDevices(map);
        else if (!OperatingSystem.IsLinux())
            return [];

        // InTheHand PairedDevices as a second source (covers Linux; also merges any
        // Windows paired entries the Win32 search missed).
        try
        {
            using var client = new BluetoothClient();
            try { client.InquiryLength = TimeSpan.FromSeconds(6); }
            catch { /* optional */ }

            try
            {
                foreach (var d in client.PairedDevices)
                    TryAddInTheHand(map, d, paired: true);
            }
            catch
            {
                // known-device list may already be populated
            }

            // Nearby inquiry — does not replace remembered/paired entries.
            try
            {
                foreach (var d in client.DiscoverDevices(8))
                    TryAddInTheHand(map, d, paired: false);
            }
            catch
            {
                // paired/remembered list alone is enough for typical use
            }
        }
        catch
        {
            // If the radio stack is unavailable, still return whatever known devices we collected.
        }

        return map.Values
            .OrderByDescending(d => d.IsPaired)
            .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Address, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void AddWindowsKnownDevices(IDictionary<string, BluetoothDeviceInfo> map)
    {
        try
        {
            foreach (var d in Win32BluetoothKnownDevices.ListRememberedAndPaired())
            {
                if (map.TryGetValue(d.Address, out var existing))
                {
                    if (d.IsPaired && !existing.IsPaired)
                        map[d.Address] = d;
                    continue;
                }

                map[d.Address] = d;
            }
        }
        catch
        {
            // Fall through to InTheHand PairedDevices.
        }
    }

    private static void TryAddInTheHand(
        IDictionary<string, BluetoothDeviceInfo> map,
        global::InTheHand.Net.Sockets.BluetoothDeviceInfo d,
        bool paired)
    {
        if (d is null)
            return;

        string raw;
        try { raw = d.DeviceAddress.ToString(); }
        catch { return; }

        var address = NormalizeAddress(raw);
        if (string.IsNullOrWhiteSpace(address))
            return;

        var name = string.IsNullOrWhiteSpace(d.DeviceName) ? address : d.DeviceName.Trim();
        var isPaired = paired || d.Authenticated;

        if (map.TryGetValue(address, out var existing))
        {
            if (isPaired && !existing.IsPaired)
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
            IsPaired = isPaired
        };
    }

    /// <summary>Normalize <c>9C139E9D8D55</c> / mixed forms to <c>AA:BB:CC:DD:EE:FF</c>.</summary>
    public static string NormalizeAddress(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var hex = new string(raw.Where(Uri.IsHexDigit).ToArray());
        if (hex.Length != 12)
            return raw.Trim().ToUpperInvariant();

        hex = hex.ToUpperInvariant();
        return string.Create(17, hex, static (span, h) =>
        {
            var o = 0;
            for (var i = 0; i < 12; i += 2)
            {
                span[o++] = h[i];
                span[o++] = h[i + 1];
                if (i < 10)
                    span[o++] = ':';
            }
        });
    }
}
