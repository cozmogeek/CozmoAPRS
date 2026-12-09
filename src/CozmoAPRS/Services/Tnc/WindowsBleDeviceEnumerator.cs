using System.Runtime.Versioning;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace CozmoAPRS.Services.Tnc;

/// <summary>
/// Lists Bluetooth LE / GATT devices via WinRT so BLE-only radios (e.g. some handhelds)
/// appear in the picker as disabled entries.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal static class WindowsBleDeviceEnumerator
{
    public static async Task<IReadOnlyList<BluetoothDeviceInfo>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        var map = new Dictionary<string, BluetoothDeviceInfo>(StringComparer.OrdinalIgnoreCase);

        // Paired-or-associated LE devices first, then the general LE selector (nearby / cached).
        await AddFromSelectorAsync(map, BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), cancellationToken)
            .ConfigureAwait(false);
        await AddFromSelectorAsync(map, BluetoothLEDevice.GetDeviceSelector(), cancellationToken)
            .ConfigureAwait(false);

        return map.Values.ToList();
    }

    private static async Task AddFromSelectorAsync(
        IDictionary<string, BluetoothDeviceInfo> map,
        string selector,
        CancellationToken cancellationToken)
    {
        DeviceInformationCollection devices;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            devices = await DeviceInformation.FindAllAsync(selector);
        }
        catch
        {
            return;
        }

        foreach (var d in devices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var address = ExtractAddress(d);
            if (string.IsNullOrWhiteSpace(address))
                continue;

            address = BluetoothDeviceCatalog.NormalizeAddress(address);
            if (string.IsNullOrWhiteSpace(address) || map.ContainsKey(address))
                continue;

            var name = string.IsNullOrWhiteSpace(d.Name) ? address : d.Name.Trim();
            var paired = d.Pairing?.IsPaired == true;
            map[address] = new BluetoothDeviceInfo
            {
                Address = address,
                Name = name,
                IsPaired = paired,
                Link = Models.Settings.BluetoothLinkKind.BleGatt
            };
        }
    }

    private static string ExtractAddress(DeviceInformation d)
    {
        // Id looks like: BluetoothLE#BluetoothLE<adapter>-<device-aa:bb:...>
        var id = d.Id ?? string.Empty;
        var dash = id.LastIndexOf('-');
        if (dash >= 0 && dash < id.Length - 1)
        {
            var tail = id[(dash + 1)..];
            if (tail.Count(c => c == ':') == 5 || tail.Count(Uri.IsHexDigit) == 12)
                return tail;
        }

        try
        {
            var le = BluetoothLEDevice.FromIdAsync(d.Id).AsTask().GetAwaiter().GetResult();
            if (le is not null)
            {
                var addr = FormatUlongAddress(le.BluetoothAddress);
                le.Dispose();
                return addr;
            }
        }
        catch
        {
            // ignore
        }

        return string.Empty;
    }

    private static string FormatUlongAddress(ulong address)
    {
        var bytes = BitConverter.GetBytes(address);
        return string.Create(17, bytes, static (span, b) =>
        {
            const string hex = "0123456789ABCDEF";
            var o = 0;
            for (var i = 5; i >= 0; i--)
            {
                var v = b[i];
                span[o++] = hex[v >> 4];
                span[o++] = hex[v & 0xF];
                if (i > 0)
                    span[o++] = ':';
            }
        });
    }
}
