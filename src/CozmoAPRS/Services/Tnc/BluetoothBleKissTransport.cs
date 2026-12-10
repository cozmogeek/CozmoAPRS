using System.Collections.Concurrent;
using System.Runtime.Versioning;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace CozmoAPRS.Services.Tnc;

/// <summary>
/// BLE GATT TNC transport. Auto-detects:
/// Mobilinkd BLE-KISS, Benshi (BTECH UV-PRO / UV-50), Radtel FFE0/FFE1/FF31, Nordic UART.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class BluetoothBleKissTransport : IKissTransport
{
    // Mobilinkd / aprs.fi BLE KISS (hessu/aprs-specs)
    private static readonly Guid KissService = Guid.Parse("00000001-ba2a-46c9-ae49-01b0961f68bb");
    private static readonly Guid KissTx = Guid.Parse("00000002-ba2a-46c9-ae49-01b0961f68bb");
    private static readonly Guid KissRx = Guid.Parse("00000003-ba2a-46c9-ae49-01b0961f68bb");

    // Benshi / BTECH UV-PRO (RadioChat / benlink) — NOT KISS
    private static readonly Guid BenshiService = Guid.Parse("00001100-d102-11e1-9b23-00025b00a5a5");
    private static readonly Guid BenshiWrite = Guid.Parse("00001101-d102-11e1-9b23-00025b00a5a5");
    private static readonly Guid BenshiIndicate = Guid.Parse("00001102-d102-11e1-9b23-00025b00a5a5");

    // Radtel RT-950 Pro and similar FFE0 serial-style KISS
    private static readonly Guid RadtelService = Guid.Parse("0000FFE0-0000-1000-8000-00805F9B34FB");
    private static readonly Guid RadtelNotify = Guid.Parse("0000FFE1-0000-1000-8000-00805F9B34FB");
    private static readonly Guid RadtelWritePreferred = Guid.Parse("0000FF31-0000-1000-8000-00805F9B34FB");
    private static readonly Guid RadtelWriteAlt = Guid.Parse("0000FFE2-0000-1000-8000-00805F9B34FB");

    // Nordic UART Service
    private static readonly Guid NusService = Guid.Parse("6E400001-B5A3-F393-E0A9-E50E24DCCA9E");
    private static readonly Guid NusRxNotify = Guid.Parse("6E400003-B5A3-F393-E0A9-E50E24DCCA9E");
    private static readonly Guid NusTxWrite = Guid.Parse("6E400002-B5A3-F393-E0A9-E50E24DCCA9E");

    private const int DiscoverAttempts = 5;
    private const int ConnectWaitSeconds = 12;
    private const int AdvertisementWaitSeconds = 8;

    /// <summary>
    /// Ferrite / Radtel BT UART module is ~9600 baud. Community KISS (RadioChat) caps chunks
    /// at 20 bytes and paces ~40–80 ms so the module UART is not overrun.
    /// </summary>
    public const int RadtelUartMaxChunkBytes = 20;
    public const int RadtelInterChunkDelayMs = 50;
    public const int RadtelInterFrameDelayMs = 80;

    private readonly TncSettings _settings;
    private readonly ConcurrentQueue<byte> _rx = new();
    private readonly SemaphoreSlim _rxSignal = new(0, int.MaxValue);
    private BluetoothLEDevice? _device;
    private GattSession? _session;
    private GattCharacteristic? _tx;
    private GattCharacteristic? _rxChar;
    private string _profileName = "BLE";
    private string _txCharLabel = "TX";
    private bool _writeWithResponse = true;
    private bool _useIndicate;
    private int _chunkSize = 20;
    private bool _open;
    private int _consecutiveProbeFailures;
    private string _lastWriteSummary = string.Empty;
    private BenshiCodec? _benshi;

    /// <summary>
    /// Stock Radtel firmware accepts FF31 writes but often does not key PTT (community: RX-only).
    /// Ferrite on the same GATT map can TX when MENU enables KISS + Bluetooth.
    /// </summary>
    public bool WarnStockFirmwareMayNotTransmit =>
        string.Equals(_profileName, "Radtel-FFE0", StringComparison.Ordinal) &&
        !LooksLikeFerriteUartBridge(_settings.BluetoothDeviceName);

    public bool IsRadtelUartBridge =>
        _profileName.StartsWith("Radtel", StringComparison.Ordinal);

    /// <summary>BTECH UV-PRO / UV-50 Benshi profile (AX.25 in HT_SEND_DATA, not KISS).</summary>
    public bool IsBenshiProfile =>
        string.Equals(_profileName, "Benshi", StringComparison.Ordinal);

    /// <summary>Last successful or attempted WriteAsync summary for amber-log TX diagnostics.</summary>
    public string LastWriteSummary => _lastWriteSummary;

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
            return _open
                ? $"ble:{label}/{_profileName}/{_txCharLabel}{(_writeWithResponse ? "+WR" : "+WNR")}"
                : $"ble:{label}";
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

        // Short active scan helps wake radios that only advertise intermittently (Radtel, etc.).
        await WaitForAdvertisementAsync(address, cancellationToken).ConfigureAwait(false);

        var device = await ResolveDeviceAsync(address, raw, cancellationToken).ConfigureAwait(false);

        try
        {
            var access = await device.RequestAccessAsync().AsTask(cancellationToken).ConfigureAwait(false);
            if (access is DeviceAccessStatus.DeniedByUser or DeviceAccessStatus.DeniedBySystem)
            {
                throw new InvalidOperationException(
                    $"BLE access denied for {raw} ({access}). Check Windows Bluetooth privacy / other apps using the radio.");
            }

            // Hold the link open; without this Windows often drops idle GATT connections quickly.
            var session = await GattSession.FromDeviceIdAsync(device.BluetoothDeviceId)
                .AsTask(cancellationToken).ConfigureAwait(false);
            if (session is not null)
            {
                session.MaintainConnection = true;
                _session = session;
            }

            await WaitUntilConnectedAsync(device, cancellationToken).ConfigureAwait(false);

            var services = await DiscoverServicesWithRetryAsync(device, raw, cancellationToken)
                .ConfigureAwait(false);

            var bound = await TryBindProfileAsync(
                    services,
                    _settings.BluetoothDeviceName,
                    cancellationToken)
                .ConfigureAwait(false);
            if (bound is null)
            {
                throw new InvalidOperationException(
                    $"No supported BLE TNC GATT profile on {raw} " +
                    "(tried Mobilinkd BLE-KISS, Benshi/UV-PRO, Radtel FFE0, Nordic UART). " +
                    "UV-PRO/UV-50: pair BLE and leave Classic SPP alone. Radtel/Ferrite: enable KISS + BT.");
            }

            _profileName = bound.Value.Profile;
            _tx = bound.Value.Tx;
            _rxChar = bound.Value.Rx;
            _txCharLabel = bound.Value.TxLabel;
            _useIndicate = bound.Value.UseIndicate;
            _benshi = IsBenshiProfile ? new BenshiCodec() : null;
            // Benshi / FF31 / BLE-KISS: write-with-response. FFE1 Ferrite: WNR.
            _writeWithResponse = PreferWriteMode(_txCharLabel, _tx.CharacteristicProperties);

            if (!_tx.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Write) &&
                !_tx.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse))
            {
                throw new InvalidOperationException($"BLE TX characteristic is not writable ({_profileName}/{_txCharLabel}).");
            }

            if (!_rxChar.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Notify) &&
                !_rxChar.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Indicate))
            {
                throw new InvalidOperationException($"BLE RX characteristic does not support notify/indicate ({_profileName}).");
            }

            await SubscribeNotifyAsync(_rxChar, _useIndicate, cancellationToken).ConfigureAwait(false);
            _rxChar.ValueChanged += OnRxValueChanged;
            var negotiated = await NegotiateChunkSizeAsync(device, cancellationToken).ConfigureAwait(false);
            _chunkSize = CapChunkForProfile(_profileName, negotiated);

            if (_benshi is not null)
            {
                // Radio stays silent until HT_STATUS_CHANGED is registered (enables DATA_RXD).
                await WriteRawGattAsync(
                        BenshiCodec.BuildRegisterHtStatusChanged(),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            device.ConnectionStatusChanged += OnConnectionStatusChanged;
            _device = device;
            _open = true;
            _consecutiveProbeFailures = 0;
            _lastWriteSummary = string.Empty;
        }
        catch (Exception ex)
        {
            try { device.ConnectionStatusChanged -= OnConnectionStatusChanged; } catch { /* ignore */ }
            try { if (_session is not null) _session.MaintainConnection = false; } catch { /* ignore */ }
            try { _session?.Dispose(); } catch { /* ignore */ }
            _session = null;
            try { device.Dispose(); } catch { /* ignore */ }
            _tx = null;
            _rxChar = null;

            throw new InvalidOperationException(FormatOpenFailure(raw, ex), ex);
        }
    }

    public async Task CloseAsync()
    {
        _open = false;
        _consecutiveProbeFailures = 0;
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
        if (device is not null)
        {
            try { device.ConnectionStatusChanged -= OnConnectionStatusChanged; } catch { /* ignore */ }
        }

        var session = _session;
        _session = null;
        if (session is not null)
        {
            try { session.MaintainConnection = false; } catch { /* ignore */ }
            try { session.Dispose(); } catch { /* ignore */ }
        }

        try { device?.Dispose(); } catch { /* ignore */ }

        _benshi?.Reset();
        _benshi = null;
        _useIndicate = false;
        while (_rx.TryDequeue(out _)) { }
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        if (_tx is null || !_open)
            throw new InvalidOperationException("BLE KISS transport is not open.");

        var payload = data.ToArray();
        if (payload.Length == 0)
            return;

        if (_benshi is not null)
        {
            await WriteBenshiAsync(payload, cancellationToken).ConfigureAwait(false);
            return;
        }

        await WriteKissStreamAsync(payload, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Amber-log hint after a GATT-accepted TX (RF key-up is radio-side).</summary>
    public string GetPostTxHint()
    {
        if (IsBenshiProfile)
        {
            return
                $"TNC TX detail: {_lastWriteSummary}. " +
                "Benshi/UV-PRO: AX.25 via HT_SEND_DATA (not KISS). Ensure APRS/digital mode on the radio.";
        }

        if (!IsRadtelUartBridge)
            return $"TNC TX detail: {_lastWriteSummary}";

        if (LooksLikeFerriteUartBridge(_settings.BluetoothDeviceName))
        {
            return
                $"TNC TX detail: {_lastWriteSummary}. " +
                "Ferrite BLE path: FFE1 WNR + TXDELAY 300ms + ≤20B pace (aprsdroid/RadioChat-style). " +
                "MENU 0 5 3=KISS (not only On), port Bluetooth, firmware ≥0.9.10. " +
                "No CPS unlock. If still no RF, check radio TX refused screen.";
        }

        return
            $"TNC TX detail: {_lastWriteSummary}. " +
            "Stock Radtel BLE often accepts writes without keying PTT (RX-only). " +
            "Ferrite KISS mode or Classic SPP may be required for RF TX.";
    }

    private async Task WriteBenshiAsync(byte[] payload, CancellationToken cancellationToken)
    {
        var benshi = _benshi ?? throw new InvalidOperationException("Benshi codec missing.");
        // KissTncService may still wrap AX.25 in KISS — unwrap data frames; else treat as AX.25.
        var ax25 = UnwrapKissDataPayload(payload) ?? payload;
        var messages = benshi.Encode(ax25, _chunkSize);
        var mode = _writeWithResponse ? "WR" : "WNR";
        var n = 0;
        try
        {
            foreach (var msg in messages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!ProbeHealthy())
                    throw new InvalidOperationException($"BLE link lost while writing ({EndpointDescription}).");

                // Atomic GATT write — do not split a Benshi message across ATT PDUs.
                await WriteRawGattAsync(msg, cancellationToken).ConfigureAwait(false);
                n++;
            }

            _lastWriteSummary =
                $"OK Benshi/{_txCharLabel}+{mode}: AX.25 {ax25.Length}B → {n} HT_SEND_DATA msg(s)";
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _lastWriteSummary = $"FAIL Benshi/{_txCharLabel}+{mode}: {ex.Message} (after {n} msgs)";
            throw;
        }
    }

    private async Task WriteKissStreamAsync(byte[] payload, CancellationToken cancellationToken)
    {
        var tx = _tx!;
        var frames = KissFraming.SplitFrames(payload);
        if (frames.Count == 0)
            frames.Add(payload);

        var chunks = 0;
        var bytesSent = 0;
        var mode = _writeWithResponse ? "WR" : "WNR";
        try
        {
            for (var fi = 0; fi < frames.Count; fi++)
            {
                var frame = frames[fi];
                var offset = 0;
                while (offset < frame.Length)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!ProbeHealthy())
                        throw new InvalidOperationException($"BLE link lost while writing ({EndpointDescription}).");

                    var len = Math.Min(_chunkSize, frame.Length - offset);
                    var chunk = frame.AsSpan(offset, len).ToArray();
                    offset += len;
                    bytesSent += len;
                    chunks++;

                    var writer = new DataWriter();
                    writer.WriteBytes(chunk);
                    var buffer = writer.DetachBuffer();

                    var status = await WriteChunkAsync(tx, buffer, cancellationToken).ConfigureAwait(false);
                    if (status != GattCommunicationStatus.Success)
                    {
                        _lastWriteSummary =
                            $"FAIL {_profileName}/{_txCharLabel}+{mode}: chunk#{chunks} {len}B status={status} " +
                            $"(sent {bytesSent - len}/{payload.Length}B, chunkCap={_chunkSize})";
                        throw new InvalidOperationException(
                            $"BLE write failed ({_profileName}/{_txCharLabel}, " +
                            $"{(_writeWithResponse ? "write-with-response" : "write-without-response")}, " +
                            $"chunk {len}B): {status}");
                    }

                    if (offset < frame.Length)
                    {
                        var paceMs = InterChunkDelayMs(_profileName, _writeWithResponse);
                        if (paceMs > 0)
                            await Task.Delay(paceMs, cancellationToken).ConfigureAwait(false);
                    }
                }

                if (fi + 1 < frames.Count && IsRadtelUartBridge)
                    await Task.Delay(RadtelInterFrameDelayMs, cancellationToken).ConfigureAwait(false);
            }

            if (IsRadtelUartBridge)
                await Task.Delay(RadtelInterFrameDelayMs, cancellationToken).ConfigureAwait(false);

            _lastWriteSummary =
                $"OK {_profileName}/{_txCharLabel}+{mode}: {payload.Length}B in {chunks}×≤{_chunkSize}B " +
                $"({frames.Count} KISS frame(s), pace {InterChunkDelayMs(_profileName, _writeWithResponse)}ms)";
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _lastWriteSummary =
                $"FAIL {_profileName}/{_txCharLabel}+{mode}: {ex.Message} " +
                $"(after {chunks} chunks / {bytesSent}/{payload.Length}B)";
            throw;
        }
    }

    private async Task WriteRawGattAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        var tx = _tx ?? throw new InvalidOperationException("BLE TX characteristic missing.");
        var writer = new DataWriter();
        writer.WriteBytes(bytes);
        var status = await WriteChunkAsync(tx, writer.DetachBuffer(), cancellationToken).ConfigureAwait(false);
        if (status != GattCommunicationStatus.Success)
        {
            throw new InvalidOperationException(
                $"BLE write failed ({_profileName}/{_txCharLabel}): {status}");
        }
    }

    /// <summary>
    /// If <paramref name="payload"/> is KISS, return the longest deframed body (AX.25 data;
    /// TXDELAY params are 1 byte). Null if not KISS.
    /// </summary>
    public static byte[]? UnwrapKissDataPayload(ReadOnlySpan<byte> payload)
    {
        if (payload.Length == 0 || payload[0] != KissFraming.Fend)
            return null;

        var decoded = new KissFraming.Deframer().Push(payload).ToList();
        if (decoded.Count == 0)
            return null;

        return decoded.OrderByDescending(p => p.Length).First();
    }

    private async Task<GattCommunicationStatus> WriteChunkAsync(
        GattCharacteristic tx,
        IBuffer buffer,
        CancellationToken cancellationToken)
    {
        // Prefer write-with-response when the characteristic supports it (Radtel FF31 / BLE-KISS).
        if (_writeWithResponse &&
            tx.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Write))
        {
            var result = await tx.WriteValueWithResultAsync(buffer)
                .AsTask(cancellationToken).ConfigureAwait(false);
            return result.Status;
        }

        if (tx.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse))
        {
            return await tx.WriteValueAsync(buffer, GattWriteOption.WriteWithoutResponse)
                .AsTask(cancellationToken).ConfigureAwait(false);
        }

        if (tx.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Write))
        {
            var result = await tx.WriteValueWithResultAsync(buffer)
                .AsTask(cancellationToken).ConfigureAwait(false);
            return result.Status;
        }

        return GattCommunicationStatus.AccessDenied;
    }

    /// <summary>Write-with-response when <see cref="GattCharacteristicProperties.Write"/> is set.</summary>
    public static bool PreferWriteWithResponse(GattCharacteristicProperties props) =>
        props.HasFlag(GattCharacteristicProperties.Write);

    /// <summary>
    /// Benshi / FF31 / BLE-KISS → write-with-response; FFE1 Ferrite UART → WNR when available.
    /// </summary>
    public static bool PreferWriteMode(string txCharLabel, GattCharacteristicProperties props)
    {
        if (string.Equals(txCharLabel, "BENSHI-TX", StringComparison.OrdinalIgnoreCase))
            return PreferWriteWithResponse(props) || props.HasFlag(GattCharacteristicProperties.Write);

        if (string.Equals(txCharLabel, "FFE1", StringComparison.OrdinalIgnoreCase) &&
            props.HasFlag(GattCharacteristicProperties.WriteWithoutResponse))
        {
            return false;
        }

        return PreferWriteWithResponse(props);
    }

    /// <summary>Cap ATT payload for Radtel/Ferrite UART bridge (~9600 baud BT module).</summary>
    public static int CapChunkForProfile(string profileName, int negotiatedChunk) =>
        profileName.StartsWith("Radtel", StringComparison.Ordinal)
            ? Math.Min(negotiatedChunk, RadtelUartMaxChunkBytes)
            : negotiatedChunk;

    public static int InterChunkDelayMs(string profileName, bool writeWithResponse)
    {
        if (profileName.StartsWith("Radtel", StringComparison.Ordinal))
            return RadtelInterChunkDelayMs;
        return writeWithResponse ? 0 : 15;
    }

    /// <summary>Ferrite default BT name is "walkie-talkie"; also match "ferrite".</summary>
    public static bool LooksLikeFerriteUartBridge(string? deviceName)
    {
        var name = (deviceName ?? string.Empty).Trim();
        if (name.Length == 0)
            return false;
        return name.Contains("walkie", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("ferrite", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!_open)
            throw new InvalidOperationException("BLE KISS transport is not open.");

        while (_rx.IsEmpty)
        {
            if (!ProbeHealthy())
                return 0;

            await _rxSignal.WaitAsync(250, cancellationToken).ConfigureAwait(false);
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
            if (!_open || _device is null)
                return false;

            if (_device.ConnectionStatus == BluetoothConnectionStatus.Connected)
            {
                _consecutiveProbeFailures = 0;
                return true;
            }

            // BLE ConnectionStatus can briefly flap; require a couple of consecutive misses
            // before declaring the link dead (avoids reconnect storms).
            _consecutiveProbeFailures++;
            return _consecutiveProbeFailures < 3;
        }
        catch
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync() => await CloseAsync().ConfigureAwait(false);

    private void OnConnectionStatusChanged(BluetoothLEDevice sender, object args)
    {
        // Wake the read loop so ProbeHealthy can observe the drop promptly.
        try { _rxSignal.Release(); } catch (SemaphoreFullException) { /* ignore */ }
    }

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

            if (_benshi is not null)
            {
                foreach (var ax25 in _benshi.Decode(bytes))
                {
                    // Present as KISS to KissTncService read loop / Deframer.
                    foreach (var b in KissFraming.Encode(ax25))
                        _rx.Enqueue(b);
                    try { _rxSignal.Release(); } catch (SemaphoreFullException) { /* ignore */ }
                }
            }
            else
            {
                foreach (var b in bytes)
                    _rx.Enqueue(b);
                try { _rxSignal.Release(); } catch (SemaphoreFullException) { /* ignore */ }
            }

            _consecutiveProbeFailures = 0;
        }
        catch
        {
            // drop notify on parse errors
        }
    }

    private static string FormatOpenFailure(string address, Exception ex)
    {
        var tip =
            "Tips: UV-PRO/UV-50 use BleGatt (Benshi), not Classic SPP. " +
            "Radtel/Ferrite: APRS→KISS(BLE), close CPS / other BLE apps, then retry.";
        return $"BLE open failed for {address}: {ex.Message}. {tip}";
    }

    private static async Task WaitForAdvertisementAsync(ulong address, CancellationToken cancellationToken)
    {
        var seen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new BluetoothLEAdvertisementWatcher
        {
            ScanningMode = BluetoothLEScanningMode.Active
        };

        void OnReceived(BluetoothLEAdvertisementWatcher _, BluetoothLEAdvertisementReceivedEventArgs e)
        {
            if (e.BluetoothAddress == address)
                seen.TrySetResult(true);
        }

        watcher.Received += OnReceived;
        try
        {
            watcher.Start();
            var delay = Task.Delay(TimeSpan.FromSeconds(AdvertisementWaitSeconds), cancellationToken);
            await Task.WhenAny(seen.Task, delay).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Scan is best-effort; continue to connect anyway.
        }
        finally
        {
            try { watcher.Received -= OnReceived; } catch { /* ignore */ }
            try { watcher.Stop(); } catch { /* ignore */ }
        }
    }

    private static async Task<BluetoothLEDevice> ResolveDeviceAsync(
        ulong address,
        string raw,
        CancellationToken cancellationToken)
    {
        // Prefer DeviceInformation path (uses Windows cache / pairing) then address lookup.
        try
        {
            var selector = BluetoothLEDevice.GetDeviceSelectorFromBluetoothAddress(address);
            var infos = await DeviceInformation.FindAllAsync(selector).AsTask(cancellationToken)
                .ConfigureAwait(false);
            if (infos.Count > 0)
            {
                var fromId = await BluetoothLEDevice.FromIdAsync(infos[0].Id).AsTask(cancellationToken)
                    .ConfigureAwait(false);
                if (fromId is not null)
                    return fromId;
            }
        }
        catch
        {
            // fall through
        }

        var device = await BluetoothLEDevice.FromBluetoothAddressAsync(address).AsTask(cancellationToken)
            .ConfigureAwait(false);
        if (device is null)
        {
            throw new InvalidOperationException(
                $"BLE device not found: {raw}. Pair it in Windows Bluetooth settings and ensure it is advertising.");
        }

        return device;
    }

    private static async Task WaitUntilConnectedAsync(
        BluetoothLEDevice device,
        CancellationToken cancellationToken)
    {
        if (device.ConnectionStatus == BluetoothConnectionStatus.Connected)
            return;

        var connected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        void Handler(BluetoothLEDevice sender, object args)
        {
            if (sender.ConnectionStatus == BluetoothConnectionStatus.Connected)
                connected.TrySetResult(true);
        }

        device.ConnectionStatusChanged += Handler;
        try
        {
            // Touching GATT services / session usually starts the connection; give it time.
            _ = device.GetGattServicesAsync(BluetoothCacheMode.Cached);

            var timeout = Task.Delay(TimeSpan.FromSeconds(ConnectWaitSeconds), cancellationToken);
            var completed = await Task.WhenAny(connected.Task, timeout).ConfigureAwait(false);
            if (completed != connected.Task &&
                device.ConnectionStatus != BluetoothConnectionStatus.Connected)
            {
                // Not fatal yet — DiscoverServicesWithRetry will still try.
            }
        }
        finally
        {
            device.ConnectionStatusChanged -= Handler;
        }
    }

    private static async Task<IReadOnlyList<GattDeviceService>> DiscoverServicesWithRetryAsync(
        BluetoothLEDevice device,
        string raw,
        CancellationToken cancellationToken)
    {
        GattCommunicationStatus lastStatus = GattCommunicationStatus.Unreachable;
        Exception? lastError = null;

        for (var attempt = 1; attempt <= DiscoverAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // First try cached (fast after a recent link); then uncached for a fresh map.
            foreach (var cache in new[] { BluetoothCacheMode.Cached, BluetoothCacheMode.Uncached })
            {
                try
                {
                    var result = await device.GetGattServicesAsync(cache)
                        .AsTask(cancellationToken).ConfigureAwait(false);
                    lastStatus = result.Status;
                    if (result.Status == GattCommunicationStatus.Success && result.Services.Count > 0)
                        return result.Services;

                    if (result.Status == GattCommunicationStatus.Success && result.Services.Count == 0)
                        lastStatus = GattCommunicationStatus.Unreachable;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            if (attempt < DiscoverAttempts)
            {
                // Back off hard on Unreachable so we do not hammer the radio every few seconds.
                var delaySec = attempt switch
                {
                    1 => 2,
                    2 => 4,
                    3 => 8,
                    _ => 12
                };
                await Task.Delay(TimeSpan.FromSeconds(delaySec), cancellationToken).ConfigureAwait(false);

                // Re-trigger a connection attempt between discovers.
                try { _ = device.GetGattServicesAsync(BluetoothCacheMode.Cached); } catch { /* ignore */ }
            }
        }

        var detail = lastError?.Message ?? lastStatus.ToString();
        throw new InvalidOperationException(
            $"BLE GATT discover failed for {raw}: {detail} after {DiscoverAttempts} attempts. " +
            "The radio was unreachable (not advertising or still held by another app).");
    }

    private static async Task SubscribeNotifyAsync(
        GattCharacteristic rx,
        bool preferIndicate,
        CancellationToken cancellationToken)
    {
        // Benshi UV-PRO: indications only — Notify CCCD looks healthy but delivers nothing.
        var primary = preferIndicate
            ? GattClientCharacteristicConfigurationDescriptorValue.Indicate
            : GattClientCharacteristicConfigurationDescriptorValue.Notify;
        var secondary = preferIndicate
            ? GattClientCharacteristicConfigurationDescriptorValue.Notify
            : GattClientCharacteristicConfigurationDescriptorValue.Indicate;

        var cccd = await rx.WriteClientCharacteristicConfigurationDescriptorAsync(primary)
            .AsTask(cancellationToken).ConfigureAwait(false);
        if (cccd == GattCommunicationStatus.Success)
            return;

        cccd = await rx.WriteClientCharacteristicConfigurationDescriptorAsync(secondary)
            .AsTask(cancellationToken).ConfigureAwait(false);
        if (cccd != GattCommunicationStatus.Success)
            throw new InvalidOperationException($"BLE notify/indicate subscribe failed: {cccd}");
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

    private static async Task<(GattCharacteristic Tx, GattCharacteristic Rx, string Profile, string TxLabel, bool UseIndicate)?> TryBindProfileAsync(
        IReadOnlyList<GattDeviceService> services,
        string? deviceName,
        CancellationToken cancellationToken)
    {
        var kiss = await TryCharsAsync(services, KissService, KissTx, KissRx, cancellationToken)
            .ConfigureAwait(false);
        if (kiss is not null)
            return (kiss.Value.Tx, kiss.Value.Rx, "BLE-KISS", "KTS_TX", false);

        // Benshi / BTECH UV-PRO / UV-50 — vendor GATT, indications, HT_SEND_DATA (not KISS).
        if (TryFindService(services, BenshiService, out var benshiSvc))
        {
            var rx = await FindCharAsync(benshiSvc, BenshiIndicate, cancellationToken).ConfigureAwait(false);
            var tx = await FindCharAsync(benshiSvc, BenshiWrite, cancellationToken).ConfigureAwait(false);
            if (rx is not null && tx is not null && IsWritable(tx))
                return (tx, rx, "Benshi", "BENSHI-TX", true);
        }

        // Radtel FFE0:
        // - Ferrite / aprsdroid-ble: KISS over BT UART on FFE1 WNR (20B paced) — same char as notify.
        // - Stock / RadioChat: prefer FF31 WR for KISS(BLE); FFE2/FFE1 fallbacks.
        if (TryFindService(services, RadtelService, out var radtelSvc))
        {
            var rx = await FindCharAsync(radtelSvc, RadtelNotify, cancellationToken).ConfigureAwait(false);
            if (rx is not null)
            {
                (GattCharacteristic Char, string Label)? txPick = null;

                if (LooksLikeFerriteUartBridge(deviceName) && IsWritable(rx))
                {
                    // APRSdroid BLE + Ferrite UART path: FFE1 write-without-response.
                    txPick = (rx, "FFE1");
                }
                else
                {
                    txPick = await FindWriteCandidateAsync(
                            services,
                            radtelSvc,
                            cancellationToken,
                            (RadtelWritePreferred, "FF31"),
                            (RadtelWriteAlt, "FFE2"))
                        .ConfigureAwait(false);

                    if (txPick is null && IsWritable(rx))
                        txPick = (rx, "FFE1");
                }

                if (txPick is not null)
                    return (txPick.Value.Char, rx, "Radtel-FFE0", txPick.Value.Label, false);
            }
        }

        var nus = await TryCharsAsync(services, NusService, NusTxWrite, NusRxNotify, cancellationToken)
            .ConfigureAwait(false);
        if (nus is not null)
            return (nus.Value.Tx, nus.Value.Rx, "Nordic-UART", "NUS_TX", false);

        return null;
    }

    private static async Task<(GattCharacteristic Char, string Label)?> FindWriteCandidateAsync(
        IReadOnlyList<GattDeviceService> allServices,
        GattDeviceService preferredService,
        CancellationToken cancellationToken,
        params (Guid Uuid, string Label)[] candidates)
    {
        foreach (var (uuid, label) in candidates)
        {
            var onPreferred = await FindCharAsync(preferredService, uuid, cancellationToken)
                .ConfigureAwait(false);
            if (onPreferred is not null && IsWritable(onPreferred))
                return (onPreferred, label);

            // Scan every service — FF31 is sometimes not under FFE0 on odd firmwares.
            foreach (var svc in allServices)
            {
                if (ReferenceEquals(svc, preferredService))
                    continue;
                var found = await FindCharAsync(svc, uuid, cancellationToken).ConfigureAwait(false);
                if (found is not null && IsWritable(found))
                    return (found, label);
            }
        }

        return null;
    }

    private static bool IsWritable(GattCharacteristic c) =>
        c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Write) ||
        c.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse);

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
            var result = await service.GetCharacteristicsForUuidAsync(uuid, BluetoothCacheMode.Cached)
                .AsTask(cancellationToken).ConfigureAwait(false);
            if (result.Status == GattCommunicationStatus.Success && result.Characteristics.Count > 0)
                return result.Characteristics[0];

            result = await service.GetCharacteristicsForUuidAsync(uuid, BluetoothCacheMode.Uncached)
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
