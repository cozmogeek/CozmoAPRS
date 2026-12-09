using CozmoAPRS.Models;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;
using CozmoAPRS.Services.Tnc;

namespace CozmoAPRS.Services;

/// <summary>
/// Unified KISS TNC service for Network KISS (TCP), Serial KISS, and Bluetooth Classic SPP KISS.
/// Handles connect/disconnect, KISS framing, keepalive/broken detection, and auto-reconnect.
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
        IKissTransport transport = tnc.Mode switch
        {
            TncMode.SerialKiss => new SerialKissTransport(clone),
            TncMode.BluetoothKiss when tnc.BluetoothLink == BluetoothLinkKind.BleGatt
                => new BluetoothBleKissTransport(clone),
            TncMode.BluetoothKiss => new BluetoothKissTransport(clone),
            _ => new TcpKissTransport(clone)
        };

        _endpoint = transport.EndpointDescription;
        // Refresh status text with the concrete endpoint while still Connecting (no state change).
        StateChanged?.Invoke(this, EventArgs.Empty);

        await TeardownSessionAsync().ConfigureAwait(false);

        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _runCts = cts;

        try
        {
            await transport.OpenAsync(cts.Token).ConfigureAwait(false);
            _transport = transport;
            _lastActivityUtc = UtcTimestamp.Now;
            State = ConnectionState.Connected;

            _readLoop = Task.Run(() => ReadLoopAsync(cts.Token), cts.Token);
            _keepaliveLoop = Task.Run(() => KeepaliveLoopAsync(cts.Token), cts.Token);
        }
        catch (Exception ex)
        {
            try { await transport.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
            _transport = null;
            State = ConnectionState.Disconnected;
            RaiseConnectionFailed($"TNC: connect failed ({_endpoint}) — {ex.Message}");
            if (_settings.Current.Tnc.AutoReconnect && IsEnabled && !cancellationToken.IsCancellationRequested)
                _ = ReconnectLaterAsync();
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

        var kiss = KissFraming.Encode(ax25Frame.Span, _settings.Current.Tnc.KissTxPort);
        await transport.WriteAsync(kiss, cancellationToken).ConfigureAwait(false);
        _lastActivityUtc = UtcTimestamp.Now;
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
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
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
        await CleanupAsync().ConfigureAwait(false);
        State = ConnectionState.Disconnected;
        if (logMessage is not null)
            RaiseConnectionFailed(logMessage);

        if (IsEnabled && _settings.Current.Tnc.AutoReconnect)
            await ReconnectLaterAsync().ConfigureAwait(false);
    }

    private async Task ReconnectLaterAsync()
    {
        try
        {
            var delaySec = Math.Clamp(_settings.Current.Tnc.ReconnectDelaySeconds, 0, 3600);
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

    private void RaiseConnectionFailed(string message) =>
        ConnectionFailed?.Invoke(this, message);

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
