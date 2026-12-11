using CozmoAPRS.Models;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;
using CozmoAPRS.Services.Tnc;

namespace CozmoAPRS.Services;

/// <summary>
/// Unified KISS TNC service for Network / Serial / Bluetooth Classic SPP / BLE GATT KISS.
/// Handles connect/disconnect, KISS framing, keepalive/broken detection, and auto-reconnect.
/// BLE reconnect uses the same configured delay as other modes (no exponential backoff).
/// </summary>
public sealed class KissTncService : IKissTncService
{
    private readonly SettingsService _settings;
    private readonly object _gate = new();
    private CancellationTokenSource? _runCts;
    private IKissTransport? _transport;
    private Task? _readLoop;
    private Task? _keepaliveLoop;
    private ConnectionState _state = ConnectionState.Disconnected;
    private bool _enabled = true;
    private DateTimeOffset _lastActivityUtc = UtcTimestamp.Now;
    private string _endpoint = "TNC";
    private int _bleReconnectFailures;

    public ConnectionState State
    {
        get { lock (_gate) return _state; }
        private set
        {
            lock (_gate)
            {
                if (_state == value)
                    return;
                _state = value;
            }
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public string StatusText => State switch
    {
        ConnectionState.Connected => $"TNC Connected to {_endpoint}",
        ConnectionState.Connecting => string.IsNullOrWhiteSpace(_endpoint) || _endpoint == "TNC"
            ? "TNC Connecting…"
            : $"TNC Connecting to {_endpoint}…",
        _ => "TNC Disconnected"
    };

    public bool IsEnabled
    {
        get { lock (_gate) return _enabled; }
        private set { lock (_gate) _enabled = value; }
    }

    public event EventHandler? StateChanged;
    public event EventHandler<byte[]>? FrameReceived;
    public event EventHandler<string>? ConnectionFailed;

    public KissTncService(SettingsService settings)
    {
        _settings = settings;
    }

    public void SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        if (!enabled)
            _ = DisconnectAsync();
        // Do not start ConnectAsync here — callers (toggle / startup / auto-reconnect)
        // invoke ConnectAsync explicitly so Connecting can be painted before any await.
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public void BeginConnecting()
    {
        if (!IsEnabled)
            IsEnabled = true;

        _endpoint = DescribeEndpoint(_settings.Current.Tnc);
        // Synchronous: yellow + "Connecting" before any TCP/serial await.
        State = ConnectionState.Connecting;
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return;

        // If UI already called BeginConnecting(), keep Connecting — never blip Disconnected/red.
        if (State != ConnectionState.Connecting)
            BeginConnecting();

        var tnc = _settings.Current.Tnc;
        var clone = CloneTnc(tnc);

        await TeardownSessionAsync().ConfigureAwait(false);

        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _runCts = cts;

        IKissTransport? transport = null;
        try
        {
            transport = tnc.Mode switch
            {
                TncMode.SerialKiss => new SerialKissTransport(clone),
                TncMode.BluetoothKiss => null, // opened below (SPP / BLE / Auto)
                _ => new TcpKissTransport(clone)
            };

            if (tnc.Mode == TncMode.BluetoothKiss)
            {
                _endpoint = DescribeEndpoint(tnc);
                StateChanged?.Invoke(this, EventArgs.Empty);
                transport = await OpenBluetoothTransportAsync(clone, cts.Token).ConfigureAwait(false);
            }
            else
            {
                _endpoint = transport!.EndpointDescription;
                StateChanged?.Invoke(this, EventArgs.Empty);
                await transport.OpenAsync(cts.Token).ConfigureAwait(false);
            }

            _transport = transport;
            _endpoint = transport.EndpointDescription;
            _lastActivityUtc = UtcTimestamp.Now;
            _bleReconnectFailures = 0;
            State = ConnectionState.Connected;
            StateChanged?.Invoke(this, EventArgs.Empty);

            if (transport is BluetoothBleKissTransport ble)
            {
                RaiseConnectionFailed($"TNC: connected — {ble.EndpointDescription}");
                if (ble.IsBenshiProfile)
                {
                    RaiseTncDebug(
                        "TNC: Benshi BLE (UV-PRO/UV-50: HT_SEND_DATA AX.25, not KISS; Classic SPP skipped).");
                }
                else
                {
                    RaiseTncDebug(
                        $"TNC: BLE KISS detail — chunk≤{BluetoothBleKissTransport.RadtelUartMaxChunkBytes}B if Radtel/Ferrite UART.");
                }

                if (BluetoothBleKissTransport.LooksLikeFerriteUartBridge(clone.BluetoothDeviceName))
                {
                    RaiseTncDebug(
                        "TNC: Ferrite BLE KISS (FFE1 UART / FF31). " +
                        "MENU 0 5 3=KISS (not only On), port Bluetooth, Ferrite ≥0.9.10. " +
                        "Radtel modules are often BLE-only — use BleGatt (Auto only probes Classic briefly).");
                }
                else if (ble.WarnStockFirmwareMayNotTransmit)
                {
                    RaiseTncDebug(
                        "TNC: Stock Radtel BLE often accepts KISS writes without keying PTT (RX-only). " +
                        "Ferrite ≥0.9.10 with MENU KISS + Bluetooth may TX over BLE GATT.");
                }
            }
            else if (transport is BluetoothKissTransport)
            {
                RaiseConnectionFailed($"TNC: connected — {transport.EndpointDescription}");
                RaiseTncDebug(
                    "TNC: Classic SPP KISS. Ferrite: MENU 0 5 3=KISS, 0 5 8=Bluetooth, 0 9 2 1=BT On.");
            }

            _readLoop = Task.Run(() => ReadLoopAsync(cts.Token), cts.Token);
            _keepaliveLoop = Task.Run(() => KeepaliveLoopAsync(cts.Token), cts.Token);
        }
        catch (Exception ex)
        {
            if (transport is not null)
            {
                try { await transport.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
            }

            _transport = null;
            State = ConnectionState.Disconnected;
            if (IsBleLink())
                _bleReconnectFailures++;

            RaiseConnectionFailed($"TNC: connect failed ({_endpoint}) — {ex.Message}");
            if (_settings.Current.Tnc.AutoReconnect && IsEnabled && !cancellationToken.IsCancellationRequested)
                _ = ReconnectLaterAsync(bleFailure: IsBleLink());
        }
    }

    /// <summary>
    /// Classic SPP, BLE GATT, or Auto. UV-PRO/UV-50 (Benshi) and Radtel/Ferrite are BLE —
    /// never probe Classic SPP for Benshi names (RFCOMM → unreachable network).
    /// Auto probes Classic briefly only for non-Benshi devices.
    /// </summary>
    private async Task<IKissTransport> OpenBluetoothTransportAsync(
        TncSettings clone,
        CancellationToken cancellationToken)
    {
        var link = clone.BluetoothLink;
        // UV-PRO / UV-50 Pro: never Classic SPP (Auto probe → "task was canceled" / unreachable network).
        if (BenshiCodec.LooksLikeBenshiName(clone.BluetoothDeviceName))
        {
            if (link != BluetoothLinkKind.BleGatt)
            {
                RaiseTncDebug(
                    "TNC: UV-PRO/UV-50 / Benshi → BleGatt only (skipping Classic SPP; no RFCOMM).");
                PersistBluetoothLink(BluetoothLinkKind.BleGatt);
            }

            clone.BluetoothLink = BluetoothLinkKind.BleGatt;
            var benshiBle = new BluetoothBleKissTransport(clone);
            await benshiBle.OpenAsync(cancellationToken).ConfigureAwait(false);
            return benshiBle;
        }

        if (link == BluetoothLinkKind.ClassicSpp)
        {
            var sppOnly = new BluetoothKissTransport(clone);
            await sppOnly.OpenAsync(cancellationToken).ConfigureAwait(false);
            return sppOnly;
        }

        if (link == BluetoothLinkKind.BleGatt)
        {
            var bleOnly = new BluetoothBleKissTransport(clone);
            await bleOnly.OpenAsync(cancellationToken).ConfigureAwait(false);
            return bleOnly;
        }

        // Auto: fast Classic probe, then BLE. Probe uses its own CTS so a timeout/fail
        // never cancels the parent token used for BLE open.
        try
        {
            RaiseTncDebug(
                $"TNC: Auto — Classic SPP probe (≤{BluetoothKissTransport.ClassicSppProbeTimeoutMs}ms)…");
            using var sppCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            sppCts.CancelAfter(BluetoothKissTransport.ClassicSppProbeTimeoutMs);
            var spp = new BluetoothKissTransport(clone);
            await spp.OpenAsync(sppCts.Token, fastFail: true).ConfigureAwait(false);
            RaiseTncDebug($"TNC: Classic SPP connected — {spp.EndpointDescription}");
            return spp;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            var reason = ex is OperationCanceledException
                ? "timed out / no RFCOMM"
                : ex.Message;
            RaiseTncDebug($"TNC: Classic SPP unavailable ({reason}); opening BLE GATT…");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var ble = new BluetoothBleKissTransport(clone);
        await ble.OpenAsync(cancellationToken).ConfigureAwait(false);
        return ble;
    }

    /// <summary>Stick BleGatt in settings so Auto reconnects do not re-probe Classic SPP.</summary>
    private void PersistBluetoothLink(BluetoothLinkKind link)
    {
        try
        {
            _settings.Current.Tnc.BluetoothLink = link;
            _settings.Save();
        }
        catch
        {
            // in-memory link on clone is enough for this connect
        }
    }

    public async Task DisconnectAsync()
    {
        await TeardownSessionAsync().ConfigureAwait(false);
        State = ConnectionState.Disconnected;
    }

    /// <summary>Cancel I/O and dispose transport without changing <see cref="State"/>.</summary>
    private async Task TeardownSessionAsync()
    {
        var cts = _runCts;
        _runCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* ignore */ }
            cts.Dispose();
        }

        await CleanupAsync().ConfigureAwait(false);
    }

    public async Task SendFrameAsync(ReadOnlyMemory<byte> ax25Frame, CancellationToken cancellationToken = default)
    {
        var transport = _transport;
        if (transport is null || State != ConnectionState.Connected)
            throw new InvalidOperationException("TNC is not connected.");

        // Benshi (UV-PRO): raw AX.25 in HT_SEND_DATA — no KISS / no TXDELAY.
        if (transport is BluetoothBleKissTransport { IsBenshiProfile: true } benshiTx)
        {
            RaiseTncDebug(
                $"TNC TX → {_endpoint}: AX.25 {ax25Frame.Length}B via Benshi HT_SEND_DATA…");
            try
            {
                await benshiTx.WriteAsync(ax25Frame, cancellationToken).ConfigureAwait(false);
                _lastActivityUtc = UtcTimestamp.Now;
                RaiseConnectionFailed($"TNC TX OK → {_endpoint}");
                RaiseTncDebug($"TNC TX detail: {benshiTx.LastWriteSummary}");
                RaiseTncDebug(benshiTx.GetPostTxHint());
            }
            catch (Exception ex)
            {
                RaiseConnectionFailed($"TNC TX FAIL → {_endpoint}: {ex.Message}");
                throw;
            }

            return;
        }

        // Bluetooth handheld TNCs (Ferrite): TXDELAY ≥100 ms before data. No AX.25 FCS (TNC adds CRC).
        var kissPort = _settings.Current.Tnc.KissTxPort;
        var ferriteName = BluetoothBleKissTransport.LooksLikeFerriteUartBridge(
            _settings.Current.Tnc.BluetoothDeviceName);
        var useTxDelay = transport is BluetoothBleKissTransport
                         || (transport is BluetoothKissTransport && ferriteName);
        var kiss = useTxDelay
            ? KissFraming.EncodeWithTxDelay(ax25Frame.Span, KissFraming.DefaultTxDelayUnits, kissPort)
            : KissFraming.Encode(ax25Frame.Span, kissPort);

        RaiseTncDebug(
            $"TNC TX → {_endpoint}: {kiss.Length}B KISS " +
            $"(AX.25 {ax25Frame.Length}B{(useTxDelay ? $", TXDELAY {KissFraming.DefaultTxDelayUnits * 10}ms" : "")})…");

        try
        {
            await transport.WriteAsync(kiss, cancellationToken).ConfigureAwait(false);
            _lastActivityUtc = UtcTimestamp.Now;

            RaiseConnectionFailed($"TNC TX OK → {_endpoint}");
            if (transport is BluetoothBleKissTransport ble)
            {
                RaiseTncDebug($"TNC TX detail: {ble.LastWriteSummary}");
                RaiseTncDebug(ble.GetPostTxHint());
            }
            else
            {
                RaiseTncDebug($"TNC TX detail: wrote {kiss.Length}B KISS (Classic SPP).");
            }
        }
        catch (Exception ex)
        {
            RaiseConnectionFailed($"TNC TX FAIL → {_endpoint}: {ex.Message}");
            throw;
        }
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        var transport = _transport;
        if (transport is null)
            return;

        var buffer = new byte[4096];
        var deframer = new KissFraming.Deframer();

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await transport.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    if (!transport.ProbeHealthy())
                        break;
                    continue;
                }

                _lastActivityUtc = UtcTimestamp.Now;
                foreach (var payload in deframer.Push(buffer.AsSpan(0, read)))
                    FrameReceived?.Invoke(this, payload);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            await HandleDisconnectAsync($"TNC: read error ({_endpoint}) — {ex.Message}")
                .ConfigureAwait(false);
            return;
        }

        await HandleDisconnectAsync($"TNC: disconnected unexpectedly from {_endpoint}")
            .ConfigureAwait(false);
    }

    private async Task KeepaliveLoopAsync(CancellationToken cancellationToken)
    {
        // BLE radios (Radtel etc.) flap ConnectionStatus; probe less often than TCP/serial.
        var intervalSec = IsBleLink() ? 15 : 5;

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(intervalSec), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var transport = _transport;
            if (transport is null || State != ConnectionState.Connected)
                continue;

            if (!transport.ProbeHealthy())
            {
                await HandleDisconnectAsync($"TNC: link lost ({_endpoint}) — keepalive probe failed")
                    .ConfigureAwait(false);
            }
        }
    }

    private async Task HandleDisconnectAsync(string? logMessage)
    {
        var wasBle = IsBleLink();
        await CleanupAsync().ConfigureAwait(false);
        State = ConnectionState.Disconnected;
        if (wasBle)
            _bleReconnectFailures++;

        if (logMessage is not null)
            RaiseConnectionFailed(logMessage);

        if (IsEnabled && _settings.Current.Tnc.AutoReconnect)
            await ReconnectLaterAsync(bleFailure: wasBle).ConfigureAwait(false);
    }

    private async Task ReconnectLaterAsync(bool bleFailure = false)
    {
        try
        {
            _ = bleFailure;
            var delaySec = ComputeReconnectDelaySeconds();
            if (delaySec > 0)
                await Task.Delay(TimeSpan.FromSeconds(delaySec)).ConfigureAwait(false);
            if (IsEnabled && State == ConnectionState.Disconnected &&
                _settings.Current.Tnc.AutoReconnect)
                await ConnectAsync().ConfigureAwait(false);
        }
        catch
        {
            // ignore; next cycle retries
        }
    }

    private int ComputeReconnectDelaySeconds()
    {
        var configured = Math.Clamp(_settings.Current.Tnc.ReconnectDelaySeconds, 0, 3600);
        return BleReconnectPolicy.ComputeDelaySeconds(configured, _bleReconnectFailures);
    }

    private bool IsBleLink() =>
        _transport is BluetoothBleKissTransport
        || (_settings.Current.Tnc.Mode == TncMode.BluetoothKiss
            && _settings.Current.Tnc.BluetoothLink is BluetoothLinkKind.BleGatt or BluetoothLinkKind.Auto
            && _transport is null);

    private void RaiseConnectionFailed(string message) =>
        ConnectionFailed?.Invoke(this, message);

    /// <summary>Verbose Bluetooth/TNC diagnostics — only when TNC Config “TNC debug logging” is on.</summary>
    private void RaiseTncDebug(string message)
    {
        if (_settings.Current.Tnc.DebugLogging)
            RaiseConnectionFailed(message);
    }

    private async Task CleanupAsync()
    {
        var transport = _transport;
        _transport = null;
        if (transport is not null)
        {
            try { await transport.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
        }

        if (_readLoop is not null)
        {
            try { await Task.WhenAny(_readLoop, Task.Delay(500)).ConfigureAwait(false); } catch { /* ignore */ }
            _readLoop = null;
        }

        if (_keepaliveLoop is not null)
        {
            try { await Task.WhenAny(_keepaliveLoop, Task.Delay(500)).ConfigureAwait(false); } catch { /* ignore */ }
            _keepaliveLoop = null;
        }
    }

    private static string DescribeEndpoint(TncSettings tnc) =>
        tnc.Mode switch
        {
            TncMode.SerialKiss => $"{tnc.ComPort}@{tnc.BaudRate}",
            TncMode.BluetoothKiss when tnc.BluetoothLink == BluetoothLinkKind.BleGatt =>
                string.IsNullOrWhiteSpace(tnc.BluetoothDeviceName)
                    ? $"ble:{tnc.BluetoothAddress}"
                    : $"ble:{tnc.BluetoothDeviceName}",
            TncMode.BluetoothKiss when tnc.BluetoothLink == BluetoothLinkKind.Auto =>
                string.IsNullOrWhiteSpace(tnc.BluetoothDeviceName)
                    ? $"bt/auto:{tnc.BluetoothAddress}"
                    : $"bt/auto:{tnc.BluetoothDeviceName}",
            TncMode.BluetoothKiss => string.IsNullOrWhiteSpace(tnc.BluetoothDeviceName)
                ? $"bt:{tnc.BluetoothAddress}"
                : $"bt:{tnc.BluetoothDeviceName}",
            _ => $"{tnc.Host}:{tnc.Port}"
        };

    private static TncSettings CloneTnc(TncSettings src) => new()
    {
        Mode = src.Mode,
        Host = src.Host,
        Port = src.Port,
        KissTxPort = src.KissTxPort,
        AutoReconnect = src.AutoReconnect,
        ReconnectDelaySeconds = src.ReconnectDelaySeconds,
        DebugLogging = src.DebugLogging,
        ComPort = src.ComPort,
        BaudRate = src.BaudRate,
        DataBits = src.DataBits,
        Parity = src.Parity,
        StopBits = src.StopBits,
        FlowControl = src.FlowControl,
        RfSpeed = src.RfSpeed,
        EolChar = src.EolChar,
        BluetoothAddress = src.BluetoothAddress,
        BluetoothDeviceName = src.BluetoothDeviceName,
        BluetoothLink = src.BluetoothLink
    };

    public async ValueTask DisposeAsync() => await DisconnectAsync().ConfigureAwait(false);
}
