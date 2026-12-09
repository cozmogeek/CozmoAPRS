using System.Runtime.InteropServices.WindowsRuntime;
using System.Runtime.Versioning;
using CozmoAPRS.Models.Settings;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Devices.Enumeration;
using Windows.Networking.Sockets;

namespace CozmoAPRS.Services.Tnc;

/// <summary>
/// Bluetooth Classic RFCOMM / SPP KISS transport. Uses WinRT RFCOMM directly
/// (InTheHand's Windows ConnectAsync throws ArgumentOutOfRangeException on empty
/// <c>Services[0]</c> when Error==Success but no SPP records are cached).
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class BluetoothKissTransport : IKissTransport
{
    private static readonly Guid SerialPortUuid = Guid.Parse("00001101-0000-1000-8000-00805F9B34FB");

    /// <summary>Auto-mode Classic probe budget — fail fast on BLE-only radios.</summary>
    public const int ClassicSppProbeTimeoutMs = 2500;

    private readonly TncSettings _settings;
    private StreamSocket? _socket;
    private Stream? _stream;
    private string _endpointDetail = "bt";

    public BluetoothKissTransport(TncSettings settings)
    {
        _settings = settings;
    }

    public string EndpointDescription
    {
        get
        {
            var addr = (_settings.BluetoothAddress ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(addr))
                return "bluetooth (no device)";

            var name = (_settings.BluetoothDeviceName ?? string.Empty).Trim();
            var label = string.IsNullOrEmpty(name) || string.Equals(name, addr, StringComparison.OrdinalIgnoreCase)
                ? addr
                : $"{name} ({addr})";
            return _socket is null ? $"bt:{label}" : $"bt:{label}/{_endpointDetail}";
        }
    }

    public bool IsOpen => _socket is not null && _stream is not null;

    public Task OpenAsync(CancellationToken cancellationToken = default) =>
        OpenAsync(cancellationToken, fastFail: false);

    /// <param name="fastFail">
    /// When true (Auto probe): cached SerialPort only — no Uncached SDP round-trips.
    /// </param>
    public async Task OpenAsync(CancellationToken cancellationToken, bool fastFail)
    {
        await CloseAsync().ConfigureAwait(false);

        var raw = (_settings.BluetoothAddress ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
            throw new InvalidOperationException("Bluetooth device address is required for Bluetooth KISS.");

        if (!TryParseAddress(raw, out var address))
            throw new InvalidOperationException($"Invalid Bluetooth address: '{raw}'.");

        cancellationToken.ThrowIfCancellationRequested();

        var device = await ResolveClassicDeviceAsync(address, raw, cancellationToken).ConfigureAwait(false);
        try
        {
            var access = await device.RequestAccessAsync().AsTask(cancellationToken).ConfigureAwait(false);
            if (access is DeviceAccessStatus.DeniedByUser or DeviceAccessStatus.DeniedBySystem)
            {
                throw new InvalidOperationException(
                    $"Classic Bluetooth access denied for {raw} ({access}). Check Windows Bluetooth privacy.");
            }

            var service = fastFail
                ? await FindRfcommServiceFastAsync(device, cancellationToken).ConfigureAwait(false)
                : await FindRfcommServiceAsync(device, cancellationToken).ConfigureAwait(false);
            if (service is null)
            {
                throw new InvalidOperationException(
                    $"No Classic RFCOMM/SPP service on {raw}. " +
                    "Device may be BLE-only — use BleGatt (or Auto, which falls through to BLE quickly).");
            }

            try
            {
                var svcAccess = await service.RequestAccessAsync().AsTask(cancellationToken).ConfigureAwait(false);
                if (svcAccess is DeviceAccessStatus.DeniedByUser or DeviceAccessStatus.DeniedBySystem)
                {
                    throw new InvalidOperationException(
                        $"RFCOMM service access denied for {raw} ({svcAccess}).");
                }

                var socket = new StreamSocket();
                try
                {
                    await socket.ConnectAsync(
                            service.ConnectionHostName,
                            service.ConnectionServiceName,
                            SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication)
                        .AsTask(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch
                {
                    try { socket.Dispose(); } catch { /* ignore */ }
                    throw;
                }

                _socket = socket;
                _stream = new StreamSocketDuplexStream(socket);
                _endpointDetail = $"RFCOMM:{service.ServiceId.Uuid.ToString("N")[..8]}";
            }
            finally
            {
                try { service.Dispose(); } catch { /* ignore */ }
            }
        }
        finally
        {
            try { device.Dispose(); } catch { /* ignore */ }
        }
    }

    public Task CloseAsync()
    {
        // Duplex stream owns the StreamSocket.
        try { _stream?.Dispose(); } catch { /* ignore */ }
        _stream = null;
        _socket = null;
        _endpointDetail = "bt";
        return Task.CompletedTask;
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        var stream = _stream ?? throw new InvalidOperationException("Bluetooth KISS transport is not open.");
        await stream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var stream = _stream ?? throw new InvalidOperationException("Bluetooth KISS transport is not open.");
        return await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
    }

    public bool ProbeHealthy()
    {
        if (_socket is null || _stream is null)
            return false;

        try
        {
            // StreamSocket has no Connected flag; treat disposed / faulted as dead.
            _ = _socket.Information.RemoteAddress;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync() => await CloseAsync().ConfigureAwait(false);

    /// <summary>Pick SerialPort UUID when present; otherwise first RFCOMM service. Null if empty.</summary>
    public static RfcommDeviceService? PickRfcommService(IReadOnlyList<RfcommDeviceService> services)
    {
        if (services is null || services.Count == 0)
            return null;

        foreach (var s in services)
        {
            if (s.ServiceId.Uuid == SerialPortUuid ||
                s.ServiceId.Uuid == RfcommServiceId.SerialPort.Uuid)
            {
                return s;
            }
        }

        return services[0];
    }

    public static bool TryParseAddress(string raw, out ulong address)
    {
        address = 0;
        var hex = new string(raw.Where(Uri.IsHexDigit).ToArray());
        if (hex.Length != 12)
            return false;

        for (var i = 0; i < 12; i += 2)
            address = (address << 8) | Convert.ToByte(hex.Substring(i, 2), 16);
        return true;
    }

    private static async Task<BluetoothDevice> ResolveClassicDeviceAsync(
        ulong address,
        string raw,
        CancellationToken cancellationToken)
    {
        try
        {
            var selector = BluetoothDevice.GetDeviceSelectorFromBluetoothAddress(address);
            var infos = await DeviceInformation.FindAllAsync(selector).AsTask(cancellationToken)
                .ConfigureAwait(false);
            if (infos.Count > 0)
            {
                var fromId = await BluetoothDevice.FromIdAsync(infos[0].Id).AsTask(cancellationToken)
                    .ConfigureAwait(false);
                if (fromId is not null)
                    return fromId;
            }
        }
        catch
        {
            // fall through
        }

        var device = await BluetoothDevice.FromBluetoothAddressAsync(address).AsTask(cancellationToken)
            .ConfigureAwait(false);
        if (device is null)
        {
            throw new InvalidOperationException(
                $"Classic Bluetooth device not found: {raw}. Pair it in Windows Bluetooth settings.");
        }

        return device;
    }

    /// <summary>Cached SerialPort only — used by Auto so BLE-only radios fail in milliseconds.</summary>
    private static async Task<RfcommDeviceService?> FindRfcommServiceFastAsync(
        BluetoothDevice device,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var spp = await device
                .GetRfcommServicesForIdAsync(RfcommServiceId.SerialPort, BluetoothCacheMode.Cached)
                .AsTask(cancellationToken)
                .ConfigureAwait(false);
            if (spp.Error == BluetoothError.Success)
                return PickRfcommService(spp.Services);
        }
        catch
        {
            // treat as no service
        }

        return null;
    }

    private static async Task<RfcommDeviceService?> FindRfcommServiceAsync(
        BluetoothDevice device,
        CancellationToken cancellationToken)
    {
        // Cached first (fast), then Uncached.
        foreach (var cache in new[] { BluetoothCacheMode.Cached, BluetoothCacheMode.Uncached })
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var spp = await device
                    .GetRfcommServicesForIdAsync(RfcommServiceId.SerialPort, cache)
                    .AsTask(cancellationToken)
                    .ConfigureAwait(false);
                if (spp.Error == BluetoothError.Success)
                {
                    var picked = PickRfcommService(spp.Services);
                    if (picked is not null)
                        return picked;
                }
            }
            catch
            {
                // try next
            }
        }

        // Any RFCOMM service (some modules don't advertise standard SerialPort UUID until connected).
        foreach (var cache in new[] { BluetoothCacheMode.Cached, BluetoothCacheMode.Uncached })
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var all = await device.GetRfcommServicesAsync(cache).AsTask(cancellationToken)
                    .ConfigureAwait(false);
                if (all.Error == BluetoothError.Success)
                {
                    var picked = PickRfcommService(all.Services);
                    if (picked is not null)
                        return picked;
                }
            }
            catch
            {
                // try next
            }
        }

        return null;
    }

    /// <summary>Read/write duplex over a WinRT <see cref="StreamSocket"/>.</summary>
    private sealed class StreamSocketDuplexStream : Stream
    {
        private readonly StreamSocket _socket;
        private readonly Stream _input;
        private readonly Stream _output;

        public StreamSocketDuplexStream(StreamSocket socket)
        {
            _socket = socket;
            _input = socket.InputStream.AsStreamForRead();
            _output = socket.OutputStream.AsStreamForWrite();
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => _output.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) =>
            _output.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) =>
            _input.Read(buffer, offset, count);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            _input.ReadAsync(buffer, offset, count, cancellationToken);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _input.ReadAsync(buffer, cancellationToken);

        public override void Write(byte[] buffer, int offset, int count) =>
            _output.Write(buffer, offset, count);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            _output.WriteAsync(buffer, offset, count, cancellationToken);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            _output.WriteAsync(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _input.Dispose(); } catch { /* ignore */ }
                try { _output.Dispose(); } catch { /* ignore */ }
                try { _socket.Dispose(); } catch { /* ignore */ }
            }

            base.Dispose(disposing);
        }
    }
}
