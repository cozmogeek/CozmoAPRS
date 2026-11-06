using System.Net.Sockets;
using System.Text;
using CozmoAPRS.Models;

namespace CozmoAPRS.Services;

/// <summary>
/// Real-enough APRS-IS TCP client.
/// - Connects and tracks state for the status stoplight.
/// - Discards all inbound IS traffic (no message RX/display from APRS-IS).
/// - iGates only RF-heard packets when EnableRfToIgate is on.
/// </summary>
public sealed class AprsIsService : IAprsIsService
{
    private readonly SettingsService _settings;
    private readonly object _gate = new();
    private CancellationTokenSource? _runCts;
    private TcpClient? _client;
    private NetworkStream? _stream;
    private Task? _readLoop;
    private ConnectionState _state = ConnectionState.Disconnected;
    private bool _enabled = true;
    private string? _connectedServer;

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

    public string? ConnectedServer
    {
        get { lock (_gate) return _connectedServer; }
        private set { lock (_gate) _connectedServer = value; }
    }

    public string StatusText => State switch
    {
        ConnectionState.Connected when ConnectedServer is not null =>
            $"APRS-IS Connected to {ConnectedServer}",
        ConnectionState.Connecting => "APRS-IS Connecting…",
        _ => "APRS-IS Disconnected"
    };

    public bool IsEnabled
    {
        get { lock (_gate) return _enabled; }
        private set { lock (_gate) _enabled = value; }
    }

    public event EventHandler? StateChanged;

    public AprsIsService(SettingsService settings)
    {
        _settings = settings;
    }

    public void SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        if (!enabled)
            _ = DisconnectAsync();
        else if (_settings.Current.AprsIs.ConnectAutomatically)
            _ = ConnectAsync();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return;

        var cfg = _settings.Current.AprsIs;
        var callsign = _settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(callsign) || string.IsNullOrWhiteSpace(cfg.Passcode))
        {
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
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, timeout.Token);
            await client.ConnectAsync(cfg.SelectedServer, cfg.ServerPort, linked.Token).ConfigureAwait(false);

            _client = client;
            _stream = client.GetStream();

            // Minimal receive filter: we discard all inbound lines for the messaging UI anyway.
            var login =
                $"user {callsign} pass {cfg.Passcode} vers CozmoAPRS 0.1 filter r/0/0/1\r\n";
            var bytes = Encoding.ASCII.GetBytes(login);
            await _stream.WriteAsync(bytes, cts.Token).ConfigureAwait(false);
            await _stream.FlushAsync(cts.Token).ConfigureAwait(false);

            ConnectedServer = cfg.SelectedServer;
            State = ConnectionState.Connected;
            _readLoop = Task.Run(() => ReadAndDiscardLoopAsync(cts.Token), cts.Token);
        }
        catch
        {
            await CleanupAsync().ConfigureAwait(false);
            ConnectedServer = null;
            State = ConnectionState.Disconnected;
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
        ConnectedServer = null;
        State = ConnectionState.Disconnected;
    }

    public async Task<bool> IgateRfHeardPacketAsync(string aprsPacket, CancellationToken cancellationToken = default)
    {
        if (!_settings.Current.AprsIs.EnableRfToIgate)
            return false;

        if (State != ConnectionState.Connected || _stream is null)
            return false;

        if (!_settings.Current.AprsIs.CanSendToAprsIs)
            return false;

        var line = aprsPacket.TrimEnd('\r', '\n') + "\r\n";
        var bytes = Encoding.ASCII.GetBytes(line);
        await _stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Intentionally discards all APRS-IS inbound traffic so messages are never received via IS.
    /// </summary>
    private async Task ReadAndDiscardLoopAsync(CancellationToken cancellationToken)
    {
        var stream = _stream;
        if (stream is null)
            return;

        var buffer = new byte[4096];
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                    break;
                // Discard: messaging UX is RF/TNC-heard only.
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            // fall through
        }

        await CleanupAsync().ConfigureAwait(false);
        ConnectedServer = null;
        State = ConnectionState.Disconnected;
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
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync().ConfigureAwait(false);
}
