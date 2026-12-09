using InTheHand.Net.Sockets;

namespace CozmoAPRS.Services.Tnc;

/// <summary>
/// Bluetooth device list for the TNC picker.
/// Classic SPP/RFCOMM devices are selectable; BLE/GATT devices are included as
/// greyed “not supported” rows so BLE-only radios are visible.
/// </summary>
public sealed class BluetoothDeviceCatalog : IBluetoothDeviceCatalog
{
    public async Task<IReadOnlyList<BluetoothDeviceInfo>> ListDevicesAsync(
        CancellationToken cancellationToken = default)
    {
        var map = new Dictionary<string, BluetoothDeviceInfo>(StringComparer.OrdinalIgnoreCase);

        await Task.Run(() => AddClassicDevices(map), cancellationToken).ConfigureAwait(false);

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            try
            {
                foreach (var ble in await WindowsBleDeviceEnumerator.ListAsync(cancellationToken)
                             .ConfigureAwait(false))
                {
                    // Dual-mode: keep Classic selectable entry; only add BLE-only addresses.
                    if (map.ContainsKey(ble.Address))
                        continue;
                    map[ble.Address] = ble;
                }
            }
            catch
            {
                // Classic list alone is still useful.
            }
        }

        return Sort(map.Values);
    }

    public IReadOnlyList<BluetoothDeviceInfo> ListDevices() =>
        ListDevicesAsync().GetAwaiter().GetResult();

    private static void AddClassicDevices(IDictionary<string, BluetoothDeviceInfo> map)
    {
        if (OperatingSystem.IsWindows())
            AddWindowsKnownDevices(map);
        else if (!OperatingSystem.IsLinux())
            return;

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

            try
            {
                foreach (var d in client.DiscoverDevices(8))
                    TryAddInTheHand(map, d, paired: false);
            }
            catch
            {
                // paired/remembered list alone is enough
            }
        }
        catch
        {
            // keep whatever was collected
        }
    }

    private static void AddWindowsKnownDevices(IDictionary<string, BluetoothDeviceInfo> map)
    {
        try
        {
            foreach (var d in Win32BluetoothKnownDevices.ListRememberedAndPaired())
                MergeClassic(map, d);
        }
        catch
        {
            // Fall through to InTheHand PairedDevices.
        }
    }

    private static void MergeClassic(
        IDictionary<string, BluetoothDeviceInfo> map,
        BluetoothDeviceInfo device)
    {
        var classic = new BluetoothDeviceInfo
        {
            Address = device.Address,
            Name = device.Name,
            IsPaired = device.IsPaired,
            Transport = BluetoothTransportKind.ClassicSpp
        };

        if (map.TryGetValue(classic.Address, out var existing))
        {
            // Classic wins over BLE for the same address (dual-mode radios).
            if (existing.Transport == BluetoothTransportKind.BleGatt ||
                (classic.IsPaired && !existing.IsPaired))
                map[classic.Address] = classic;
            return;
        }

        map[classic.Address] = classic;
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
        MergeClassic(map, new BluetoothDeviceInfo
        {
            Address = address,
            Name = name,
            IsPaired = paired || d.Authenticated,
            Transport = BluetoothTransportKind.ClassicSpp
        });
    }

    private static List<BluetoothDeviceInfo> Sort(IEnumerable<BluetoothDeviceInfo> values) =>
        values
            .OrderBy(d => d.Transport == BluetoothTransportKind.ClassicSpp ? 0 : 1)
            .ThenByDescending(d => d.IsPaired)
            .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Address, StringComparer.OrdinalIgnoreCase)
            .ToList();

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
