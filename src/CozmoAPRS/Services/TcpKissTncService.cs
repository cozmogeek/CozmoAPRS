using System.Net.Sockets;
using CozmoAPRS.Models;
using CozmoAPRS.Models.Settings;

namespace CozmoAPRS.Services;

/// <summary>
/// TCP/IP KISS TNC client with keepalive probing and optional auto-reconnect.
/// Serial KISS remains available via settings for a future transport implementation.
/// </summary>
public sealed class TcpKissTncService : IKissTncService
{
    private readonly SettingsService _settings;
    private readonly object _gate = new();
    private CancellationTokenSource? _runCts;
    private TcpClient? _client;
    private NetworkStream? _stream;
    private Task? _readLoop;
    private Task? _keepaliveLoop;
    private ConnectionState _state = ConnectionState.Disconnected;
    private bool _enabled = true;
    private DateTimeOffset _lastActivityUtc = UtcTimestamp.Now;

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

    public string StatusText
    {
        get
        {
            var tnc = _settings.Current.Tnc;
            return State switch
            {
                ConnectionState.Connected => $"TNC Connected to {tnc.Host}:{tnc.Port}",
                ConnectionState.Connecting => $"TNC Connecting to {tnc.Host}:{tnc.Port}…",
                _ => "TNC Disconnected"
            };
        }
    }

    public bool IsEnabled
    {
        get { lock (_gate) return _enabled; }
        private set { lock (_gate) _enabled = value; }
    }

    public event EventHandler? StateChanged;
    public event EventHandler<byte[]>? FrameReceived;

    public TcpKissTncService(SettingsService settings)
    {
        _settings = settings;
    }

    public void SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        if (!enabled)
            _ = DisconnectAsync();
        else if (_settings.Current.Tnc.AutoReconnect)
            _ = ConnectAsync();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return;

        var tnc = _settings.Current.Tnc;
        if (tnc.Mode != TncMode.NetworkKiss)
        {
            // Serial KISS is configured but not yet implemented in v1 scaffold.
            State = ConnectionState.Disconnected;
            return;
        }

        await DisconnectAsync().ConfigureAwait(false);

        State = ConnectionState.Connecting;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _runCts = cts;

        try
        {
            var client = new TcpClient();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, timeout.Token);
            await client.ConnectAsync(tnc.Host, tnc.Port, linked.Token).ConfigureAwait(false);
            client.NoDelay = true;
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);

            _client = client;
            _stream = client.GetStream();
            _lastActivityUtc = UtcTimestamp.Now;
            State = ConnectionState.Connected;

            _readLoop = Task.Run(() => ReadLoopAsync(cts.Token), cts.Token);
            _keepaliveLoop = Task.Run(() => KeepaliveLoopAsync(cts.Token), cts.Token);
        }
        catch
        {
            await CleanupAsync().ConfigureAwait(false);
            State = ConnectionState.Disconnected;
            if (_settings.Current.Tnc.AutoReconnect && IsEnabled && !cancellationToken.IsCancellationRequested)
                _ = ReconnectLaterAsync();
        }
    }

    public async Task DisconnectAsync()
    {
        var cts = _runCts;
        _runCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* ignore */ }
            cts.Dispose();
        }

        await CleanupAsync().ConfigureAwait(false);
        State = ConnectionState.Disconnected;
    }

    public async Task SendFrameAsync(ReadOnlyMemory<byte> ax25Frame, CancellationToken cancellationToken = default)
    {
        var stream = _stream;
        if (stream is null || State != ConnectionState.Connected)
            throw new InvalidOperationException("TNC is not connected.");

        // KISS frame: FEND, CMD|PORT, payload with escaping, FEND
        const byte Fend = 0xC0;
        const byte Fesc = 0xDB;
        const byte Tfend = 0xDC;
        const byte Tfesc = 0xDD;

        var port = (byte)(_settings.Current.Tnc.KissTxPort & 0x0F);
        var command = (byte)(port << 4); // data frame on selected port

        using var ms = new MemoryStream();
        ms.WriteByte(Fend);
        ms.WriteByte(command);
        var payload = ax25Frame.ToArray();
        foreach (var b in payload)
        {
            if (b == Fend)
            {
                ms.WriteByte(Fesc);
                ms.WriteByte(Tfend);
            }
            else if (b == Fesc)
            {
                ms.WriteByte(Fesc);
                ms.WriteByte(Tfesc);
            }
            else
            {
                ms.WriteByte(b);
            }
        }
        ms.WriteByte(Fend);

        await stream.WriteAsync(ms.ToArray(), cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        _lastActivityUtc = UtcTimestamp.Now;
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        var stream = _stream;
        if (stream is null)
            return;

        var buffer = new byte[4096];
        var frame = new List<byte>();
        var inFrame = false;
        var escaped = false;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                    break;

                _lastActivityUtc = UtcTimestamp.Now;
                for (var i = 0; i < read; i++)
                {
                    var b = buffer[i];
                    if (!inFrame)
                    {
                        if (b == 0xC0)
                        {
                            inFrame = true;
                            frame.Clear();
                            escaped = false;
                        }
                        continue;
                    }

                    if (b == 0xC0)
                    {
                        if (frame.Count > 1)
                        {
                            // Skip KISS command byte
                            var payload = frame.Skip(1).ToArray();
                            FrameReceived?.Invoke(this, payload);
                        }
                        frame.Clear();
                        escaped = false;
                        continue;
                    }

                    if (escaped)
                    {
                        frame.Add(b == 0xDC ? (byte)0xC0 : b == 0xDD ? (byte)0xDB : b);
                        escaped = false;
                    }
                    else if (b == 0xDB)
                    {
                        escaped = true;
                    }
                    else
                    {
                        frame.Add(b);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            // fall through to reconnect path
        }

        await HandleDisconnectAsync().ConfigureAwait(false);
    }

    private async Task KeepaliveLoopAsync(CancellationToken cancellationToken)
    {
        // Detect broken TCP sockets that don't raise ReadAsync promptly.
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

            var client = _client;
            if (client is null || State != ConnectionState.Connected)
                continue;

            var idle = UtcTimestamp.Now - _lastActivityUtc;
            var connected = client.Connected;
            try
            {
                // Poll: readable with 0 bytes means remote closed.
                if (client.Client.Poll(0, SelectMode.SelectRead) && client.Available == 0)
                    connected = false;
            }
            catch
            {
                connected = false;
            }

            if (!connected || idle > TimeSpan.FromSeconds(60))
            {
                // After long idle, try a zero-length write probe by checking Connected again.
                if (!connected)
                    await HandleDisconnectAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task HandleDisconnectAsync()
    {
        await CleanupAsync().ConfigureAwait(false);
        State = ConnectionState.Disconnected;
        if (IsEnabled && _settings.Current.Tnc.AutoReconnect)
            await ReconnectLaterAsync().ConfigureAwait(false);
    }

    private async Task ReconnectLaterAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            if (IsEnabled && State == ConnectionState.Disconnected)
                await ConnectAsync().ConfigureAwait(false);
        }
        catch
        {
            // ignore reconnect failures; loop will retry
        }
    }

    private async Task CleanupAsync()
    {
        try { _stream?.Dispose(); } catch { /* ignore */ }
        _stream = null;
        try { _client?.Dispose(); } catch { /* ignore */ }
        _client = null;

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

    public async ValueTask DisposeAsync() => await DisconnectAsync().ConfigureAwait(false);
}
