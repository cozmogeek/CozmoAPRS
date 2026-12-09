using System.Collections.Concurrent;
using System.Runtime.Versioning;
using CozmoAPRS.Models.Settings;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace CozmoAPRS.Services.Tnc;

/// <summary>
/// BLE GATT KISS transport. Auto-detects common TNC profiles:
/// Mobilinkd/aprs.fi BLE-KISS, Radtel FFE0/FFE1/FF31, Nordic UART (NUS).
/// RX notifications feed a queue; TX writes KISS bytes (chunked for ATT MTU).
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class BluetoothBleKissTransport : IKissTransport
{
    // Mobilinkd / aprs.fi BLE KISS (hessu/aprs-specs)
    private static readonly Guid KissService = Guid.Parse("00000001-ba2a-46c9-ae49-01b0961f68bb");
    private static readonly Guid KissTx = Guid.Parse("00000002-ba2a-46c9-ae49-01b0961f68bb");
    private static readonly Guid KissRx = Guid.Parse("00000003-ba2a-46c9-ae49-01b0961f68bb");

    // Radtel RT-950 Pro and similar FFE0 serial-style KISS
    private static readonly Guid RadtelService = Guid.Parse("0000FFE0-0000-1000-8000-00805F9B34FB");
    private static readonly Guid RadtelNotify = Guid.Parse("0000FFE1-0000-1000-8000-00805F9B34FB");
    private static readonly Guid RadtelWritePreferred = Guid.Parse("0000FF31-0000-1000-8000-00805F9B34FB");
    private static readonly Guid RadtelWriteAlt = Guid.Parse("0000FFE2-0000-1000-8000-00805F9B34FB");

    // Nordic UART Service
    private static readonly Guid NusService = Guid.Parse("6E400001-B5A3-F393-E0A9-E50E24DCCA9E");
    private static readonly Guid NusRxNotify = Guid.Parse("6E400003-B5A3-F393-E0A9-E50E24DCCA9E");
    private static readonly Guid NusTxWrite = Guid.Parse("6E400002-B5A3-F393-E0A9-E50E24DCCA9E");

    private readonly TncSettings _settings;
    private readonly ConcurrentQueue<byte> _rx = new();
    private readonly SemaphoreSlim _rxSignal = new(0, int.MaxValue);
    private BluetoothLEDevice? _device;
    private GattCharacteristic? _tx;
    private GattCharacteristic? _rxChar;
    private string _profileName = "BLE";
    private int _chunkSize = 20;
    private bool _open;

    public BluetoothBleKissTransport(TncSettings settings)
    {
        _settings = settings;
    }

    public string EndpointDescription
    {
        get
        {
            var addr = (_settings.BluetoothAddress ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(addr))
                return "ble (no device)";

            var name = (_settings.BluetoothDeviceName ?? string.Empty).Trim();
            var label = string.IsNullOrEmpty(name) || string.Equals(name, addr, StringComparison.OrdinalIgnoreCase)
                ? addr
                : $"{name} ({addr})";
            return _open ? $"ble:{label}/{_profileName}" : $"ble:{label}";
        }
    }

    public bool IsOpen => _open && _device?.ConnectionStatus == BluetoothConnectionStatus.Connected;

    public async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        await CloseAsync().ConfigureAwait(false);

        var raw = (_settings.BluetoothAddress ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
            throw new InvalidOperationException("Bluetooth device address is required for BLE KISS.");

        if (!TryParseAddress(raw, out var address))
            throw new InvalidOperationException($"Invalid Bluetooth address: '{raw}'.");

        cancellationToken.ThrowIfCancellationRequested();

        var device = await BluetoothLEDevice.FromBluetoothAddressAsync(address).AsTask(cancellationToken)
            .ConfigureAwait(false);
        if (device is null)
            throw new InvalidOperationException($"BLE device not found: {raw}");

        try
        {
            var servicesResult = await device.GetGattServicesAsync(BluetoothCacheMode.Uncached)
                .AsTask(cancellationToken).ConfigureAwait(false);
            if (servicesResult.Status != GattCommunicationStatus.Success)
                throw new InvalidOperationException($"BLE GATT discover failed: {servicesResult.Status}");

            var bound = await TryBindProfileAsync(servicesResult.Services, cancellationToken)
                .ConfigureAwait(false);
            if (bound is null)
            {
                throw new InvalidOperationException(
                    "No supported BLE KISS GATT profile found (tried Mobilinkd BLE-KISS, Radtel FFE0, Nordic UART).");
            }

            _profileName = bound.Value.Profile;
            _tx = bound.Value.Tx;
            _rxChar = bound.Value.Rx;

            if (!_tx.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Write) &&
                !_tx.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse))
            {
                throw new InvalidOperationException($"BLE TX characteristic is not writable ({_profileName}).");
            }

            if (!_rxChar.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Notify) &&
                !_rxChar.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Indicate))
            {
                throw new InvalidOperationException($"BLE RX characteristic does not support notify ({_profileName}).");
            }

            var cccd = await _rxChar.WriteClientCharacteristicConfigurationDescriptorAsync(
                    GattClientCharacteristicConfigurationDescriptorValue.Notify)
                .AsTask(cancellationToken).ConfigureAwait(false);
            if (cccd != GattCommunicationStatus.Success)
            {
                cccd = await _rxChar.WriteClientCharacteristicConfigurationDescriptorAsync(
                        GattClientCharacteristicConfigurationDescriptorValue.Indicate)
                    .AsTask(cancellationToken).ConfigureAwait(false);
                if (cccd != GattCommunicationStatus.Success)
                    throw new InvalidOperationException($"BLE notify subscribe failed: {cccd}");
            }

            _rxChar.ValueChanged += OnRxValueChanged;
            _chunkSize = await NegotiateChunkSizeAsync(device, cancellationToken).ConfigureAwait(false);
            _device = device;
            _open = true;
        }
        catch
        {
            try { device.Dispose(); } catch { /* ignore */ }
            _tx = null;
            _rxChar = null;
            throw;
        }
    }

    public async Task CloseAsync()
    {
        _open = false;
        var rx = _rxChar;
        _rxChar = null;
        _tx = null;

        if (rx is not null)
        {
            try { rx.ValueChanged -= OnRxValueChanged; } catch { /* ignore */ }
            try
            {
                await rx.WriteClientCharacteristicConfigurationDescriptorAsync(
                    GattClientCharacteristicConfigurationDescriptorValue.None);
            }
            catch { /* ignore */ }
        }

        var device = _device;
        _device = null;
        try { device?.Dispose(); } catch { /* ignore */ }

        while (_rx.TryDequeue(out _)) { }
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        var tx = _tx ?? throw new InvalidOperationException("BLE KISS transport is not open.");
        if (!_open)
            throw new InvalidOperationException("BLE KISS transport is not open.");

        var payload = data.ToArray();
        var offset = 0;
        while (offset < payload.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var len = Math.Min(_chunkSize, payload.Length - offset);
            var chunk = payload.AsSpan(offset, len).ToArray();
            offset += len;

            var writer = new DataWriter();
            writer.WriteBytes(chunk);
            var buffer = writer.DetachBuffer();

            GattCommunicationStatus status;
            if (tx.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse))
            {
                status = await tx.WriteValueAsync(buffer, GattWriteOption.WriteWithoutResponse)
                    .AsTask(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var result = await tx.WriteValueWithResultAsync(buffer)
                    .AsTask(cancellationToken).ConfigureAwait(false);
                status = result.Status;
            }

            if (status != GattCommunicationStatus.Success)
                throw new InvalidOperationException($"BLE write failed ({_profileName}): {status}");
        }
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!_open)
            throw new InvalidOperationException("BLE KISS transport is not open.");

        while (_rx.IsEmpty)
        {
            if (!ProbeHealthy())
                return 0;

            await _rxSignal.WaitAsync(200, cancellationToken).ConfigureAwait(false);
        }

        var count = 0;
        while (count < buffer.Length && _rx.TryDequeue(out var b))
            buffer.Span[count++] = b;
        return count;
    }

    public bool ProbeHealthy()
    {
        try
        {
            return _open && _device is not null &&
                   _device.ConnectionStatus == BluetoothConnectionStatus.Connected;
        }
        catch
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync() => await CloseAsync().ConfigureAwait(false);

    private void OnRxValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        try
        {
            var reader = DataReader.FromBuffer(args.CharacteristicValue);
            var len = (int)reader.UnconsumedBufferLength;
            if (len <= 0)
                return;

            var bytes = new byte[len];
            reader.ReadBytes(bytes);
            foreach (var b in bytes)
                _rx.Enqueue(b);
            try { _rxSignal.Release(); } catch (SemaphoreFullException) { /* ignore */ }
        }
        catch
        {
            // drop notify on parse errors
        }
    }

    private static async Task<int> NegotiateChunkSizeAsync(
        BluetoothLEDevice device,
        CancellationToken cancellationToken)
    {
        try
        {
            var session = await GattSession.FromDeviceIdAsync(device.BluetoothDeviceId)
                .AsTask(cancellationToken).ConfigureAwait(false);
            if (session is not null && session.MaxPduSize > 3)
                return Math.Clamp(session.MaxPduSize - 3, 20, 512);
        }
        catch
        {
            // keep default
        }

        return 20;
    }

    private static async Task<(GattCharacteristic Tx, GattCharacteristic Rx, string Profile)?> TryBindProfileAsync(
        IReadOnlyList<GattDeviceService> services,
        CancellationToken cancellationToken)
    {
        // 1) Mobilinkd / aprs.fi BLE-KISS
        var kiss = await TryCharsAsync(services, KissService, KissTx, KissRx, cancellationToken)
            .ConfigureAwait(false);
        if (kiss is not null)
            return (kiss.Value.Tx, kiss.Value.Rx, "BLE-KISS");

        // 2) Radtel FFE0 — prefer FF31 write, then FFE2, then FFE1
        if (TryFindService(services, RadtelService, out var radtelSvc))
        {
            var rx = await FindCharAsync(radtelSvc, RadtelNotify, cancellationToken).ConfigureAwait(false);
            if (rx is not null)
            {
                var tx =
                    await FindCharAsync(radtelSvc, RadtelWritePreferred, cancellationToken).ConfigureAwait(false)
                    ?? await FindCharAsync(radtelSvc, RadtelWriteAlt, cancellationToken).ConfigureAwait(false)
                    ?? rx;
                return (tx, rx, "Radtel-FFE0");
            }
        }

        // 3) Nordic UART
        var nus = await TryCharsAsync(services, NusService, NusTxWrite, NusRxNotify, cancellationToken)
            .ConfigureAwait(false);
        if (nus is not null)
            return (nus.Value.Tx, nus.Value.Rx, "Nordic-UART");

        return null;
    }

    private static async Task<(GattCharacteristic Tx, GattCharacteristic Rx)?> TryCharsAsync(
        IReadOnlyList<GattDeviceService> services,
        Guid serviceUuid,
        Guid txUuid,
        Guid rxUuid,
        CancellationToken cancellationToken)
    {
        if (!TryFindService(services, serviceUuid, out var service))
            return null;

        var tx = await FindCharAsync(service, txUuid, cancellationToken).ConfigureAwait(false);
        var rx = await FindCharAsync(service, rxUuid, cancellationToken).ConfigureAwait(false);
        if (tx is null || rx is null)
            return null;
        return (tx, rx);
    }

    private static bool TryFindService(
        IReadOnlyList<GattDeviceService> services,
        Guid uuid,
        out GattDeviceService service)
    {
        service = services.FirstOrDefault(s => s.Uuid == uuid)!;
        return service is not null;
    }

    private static async Task<GattCharacteristic?> FindCharAsync(
        GattDeviceService service,
        Guid uuid,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await service.GetCharacteristicsForUuidAsync(uuid, BluetoothCacheMode.Uncached)
                .AsTask(cancellationToken).ConfigureAwait(false);
            if (result.Status == GattCommunicationStatus.Success && result.Characteristics.Count > 0)
                return result.Characteristics[0];
        }
        catch
        {
            // ignore
        }

        return null;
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
}
