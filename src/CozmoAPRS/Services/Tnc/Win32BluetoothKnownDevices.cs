using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CozmoAPRS.Services.Tnc;

/// <summary>
/// Enumerates Windows Bluetooth Classic devices that are already paired/remembered
/// (and optionally connected), without requiring a live inquiry scan. Windows often
/// keeps a device "paired" in Settings until the first RFCOMM connect; those still
/// appear here via <c>fReturnRemembered</c> / <c>fReturnAuthenticated</c>.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Win32BluetoothKnownDevices
{
    public static IReadOnlyList<BluetoothDeviceInfo> ListRememberedAndPaired()
    {
        var map = new Dictionary<string, BluetoothDeviceInfo>(StringComparer.OrdinalIgnoreCase);

        // Remembered + authenticated, no inquiry — fast, includes offline paired TNCs.
        foreach (var d in Find(authenticated: true, remembered: true, connected: true, unknown: false, inquiry: false))
            map[d.Address] = d;

        // Authenticated-only pass (some stacks flag paired devices without Remembered).
        foreach (var d in Find(authenticated: true, remembered: false, connected: true, unknown: false, inquiry: false))
        {
            if (!map.ContainsKey(d.Address))
                map[d.Address] = d;
        }

        // Remembered-only pass (pair-until-connect / cached devices that are not yet "Authenticated").
        foreach (var d in Find(authenticated: false, remembered: true, connected: true, unknown: false, inquiry: false))
        {
            if (!map.ContainsKey(d.Address))
                map[d.Address] = d;
        }

        return map.Values.ToList();
    }

    private static IEnumerable<BluetoothDeviceInfo> Find(
        bool authenticated,
        bool remembered,
        bool connected,
        bool unknown,
        bool inquiry)
    {
        var search = new BLUETOOTH_DEVICE_SEARCH_PARAMS
        {
            dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_SEARCH_PARAMS>(),
            fReturnAuthenticated = authenticated,
            fReturnRemembered = remembered,
            fReturnUnknown = unknown,
            fReturnConnected = connected,
            fIssueInquiry = inquiry,
            cTimeoutMultiplier = 0,
            hRadio = IntPtr.Zero
        };

        var info = new BLUETOOTH_DEVICE_INFO
        {
            dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>()
        };

        var find = BluetoothFindFirstDevice(ref search, ref info);
        if (find == IntPtr.Zero)
            yield break;

        try
        {
            do
            {
                var address = FormatAddress(info.Address);
                if (string.IsNullOrWhiteSpace(address))
                    continue;

                var name = string.IsNullOrWhiteSpace(info.szName) ? address : info.szName.Trim();
                yield return new BluetoothDeviceInfo
                {
                    Address = address,
                    Name = name,
                    IsPaired = info.fAuthenticated || info.fRemembered
                };

                info = new BLUETOOTH_DEVICE_INFO
                {
                    dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>()
                };
            }
            while (BluetoothFindNextDevice(find, ref info));
        }
        finally
        {
            BluetoothFindDeviceClose(find);
        }
    }

    private static string FormatAddress(ulong address)
    {
        // Windows BLUETOOTH_ADDRESS is little-endian in the low 6 bytes.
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BLUETOOTH_DEVICE_SEARCH_PARAMS
    {
        public uint dwSize;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnAuthenticated;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnUnknown;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool fIssueInquiry;
        public byte cTimeoutMultiplier;
        public IntPtr hRadio;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEMTIME
    {
        public ushort wYear, wMonth, wDayOfWeek, wDay, wHour, wMinute, wSecond, wMilliseconds;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BLUETOOTH_DEVICE_INFO
    {
        public uint dwSize;
        public ulong Address;
        public uint ulClassofDevice;
        [MarshalAs(UnmanagedType.Bool)] public bool fConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool fRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool fAuthenticated;
        public SYSTEMTIME stLastSeen;
        public SYSTEMTIME stLastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
        public string szName;
    }

    [DllImport("bthprops.cpl", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr BluetoothFindFirstDevice(
        ref BLUETOOTH_DEVICE_SEARCH_PARAMS search,
        ref BLUETOOTH_DEVICE_INFO info);

    [DllImport("bthprops.cpl", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool BluetoothFindNextDevice(IntPtr find, ref BLUETOOTH_DEVICE_INFO info);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindDeviceClose(IntPtr find);
}
