using System.Net.Sockets;
using System.Text;
using CozmoAPRS.Models;
using CozmoAPRS.Protocol;

namespace CozmoAPRS.Services;

/// <summary>
/// Real-enough APRS-IS TCP client.
/// - Connects and tracks state for the status stoplight.
/// - Watches # logresp / server comment lines for login failures (shown in history).
/// - Does not surface APRS-IS message traffic into the inbox.
/// - iGates only RF-heard packets when EnableRfToIgate is on.
/// </summary>
public sealed class AprsIsService : IAprsIsService
{
    private readonly SettingsService _settings;
    private readonly object _gate = new();
    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _reconnectCts;
    private TcpClient? _client;
    private NetworkStream? _stream;
    private Task? _readLoop;
    private ConnectionState _state = ConnectionState.Disconnected;
    private bool _enabled = true;
    private string? _connectedServer;
    private bool _loginRejected;
    private string? _lastIgateSkipError;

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
        private set
        {
            lock (_gate)
            {
                if (string.Equals(_connectedServer, value, StringComparison.Ordinal))
                    return;
                _connectedServer = value;
            }
            // Refresh status text when logresp replaces DNS host with site id (e.g. T2RDU).
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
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
    public event EventHandler? ServerActivity;
    public event EventHandler<string>? ServerError;
    public event EventHandler<string>? DebugLog;

    public AprsIsService(SettingsService settings)
    {
        _settings = settings;
    }

    public void SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        if (!enabled)
        {
            CancelPendingReconnect();
            _ = DisconnectAsync();
        }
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
        if (string.IsNullOrWhiteSpace(callsign))
        {
            State = ConnectionState.Disconnected;
            RaiseError("APRS-IS: set your callsign in APRS Config before connecting.");
            return;
        }

        if (string.IsNullOrWhiteSpace(cfg.Passcode))
        {
            State = ConnectionState.Disconnected;
            RaiseError("APRS-IS: passcode is required (login will be rejected without it).");
            return;
        }

        // Tear down without CancelPendingReconnect — auto-reconnect calls us with its CTS.
        await TeardownSessionAsync(logDisconnect: false).ConfigureAwait(false);
        State = ConnectionState.Connecting;
        _loginRejected = false;
        _lastIgateSkipError = null;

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

            var login =
                $"user {callsign} pass {cfg.Passcode} vers CozmoAPRS 0.1 filter r/0/0/1\r\n";
            var bytes = Encoding.ASCII.GetBytes(login);
            await _stream.WriteAsync(bytes, cts.Token).ConfigureAwait(false);
            await _stream.FlushAsync(cts.Token).ConfigureAwait(false);

            ConnectedServer = cfg.SelectedServer;
            State = ConnectionState.Connected;
            RaiseDebug($"APRS-IS: connected to {cfg.SelectedServer}:{cfg.ServerPort} as {callsign}");
            _readLoop = Task.Run(() => ReadLoopAsync(cts.Token), cts.Token);
        }
        catch (Exception ex)
        {
            await CleanupAsync().ConfigureAwait(false);
            ConnectedServer = null;
            State = ConnectionState.Disconnected;
            RaiseError($"APRS-IS: connect failed — {ex.Message}");
            ScheduleReconnect();
        }
    }

    public async Task DisconnectAsync()
    {
        CancelPendingReconnect();
        await TeardownSessionAsync(logDisconnect: true).ConfigureAwait(false);
    }

    private async Task TeardownSessionAsync(bool logDisconnect)
    {
        // Only log when tearing down a live session (not the pre-connect cleanup).
        var wasConnected = State == ConnectionState.Connected || _client is not null;
        var server = ConnectedServer;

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
        if (logDisconnect && wasConnected)
            RaiseDebug(server is null
                ? "APRS-IS: disconnected"
                : $"APRS-IS: disconnected from {server}");
    }

    public async Task<bool> IgateRfHeardPacketAsync(string aprsPacket, CancellationToken cancellationToken = default)
    {
        if (!_settings.Current.AprsIs.EnableRfToIgate)
            return false;

        if (_loginRejected)
        {
            RaiseIgateSkipOnce("APRS-IS: iGate skipped — login was rejected (unverified).");
            return false;
        }

        if (State != ConnectionState.Connected || _stream is null)
        {
            RaiseIgateSkipOnce("APRS-IS: iGate failed — not connected.");
            return false;
        }

        if (!_settings.Current.AprsIs.CanSendToAprsIs)
        {
            RaiseIgateSkipOnce("APRS-IS: iGate failed — passcode is required.");
            return false;
        }

        try
        {
            var line = aprsPacket.TrimEnd('\r', '\n') + "\r\n";
            var bytes = Encoding.ASCII.GetBytes(line);
            await _stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            _lastIgateSkipError = null;
            RaiseDebug($"APRS-IS: iGate submit — {TruncateForLog(aprsPacket)}");
            return true;
        }
        catch (Exception ex)
        {
            RaiseError($"APRS-IS: iGate write failed — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Reads APRS-IS lines: surfaces # logresp / server errors; never feeds packets into the inbox.
    /// </summary>
    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        var stream = _stream;
        if (stream is null)
            return;

        var buffer = new byte[4096];
        var pending = new StringBuilder();

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    RaiseError("APRS-IS: server closed the connection.");
                    break;
                }

                pending.Append(Encoding.ASCII.GetString(buffer, 0, read));
                while (true)
                {
                    var text = pending.ToString();
                    var nl = text.IndexOfAny(['\r', '\n']);
                    if (nl < 0)
                        break;

                    var line = text[..nl];
                    var skip = 1;
                    if (nl + 1 < text.Length && text[nl] == '\r' && text[nl + 1] == '\n')
                        skip = 2;
                    pending.Clear();
                    pending.Append(text[(nl + skip)..]);

                    HandleServerLine(line);
                }
            }
        }
        catch (OperationCanceledException)
        {
            return; // intentional DisconnectAsync — debug line emitted there
        }
        catch (Exception ex)
        {
            RaiseError($"APRS-IS: read error — {ex.Message}");
        }

        var server = ConnectedServer;
        await CleanupAsync().ConfigureAwait(false);
        ConnectedServer = null;
        State = ConnectionState.Disconnected;
        RaiseDebug(server is null
            ? "APRS-IS: disconnected (connection ended)"
            : $"APRS-IS: disconnected from {server} (connection ended)");
        ScheduleReconnect();
    }

    private void ScheduleReconnect()
    {
        if (!IsEnabled || _loginRejected || !_settings.Current.AprsIs.ConnectAutomatically)
            return;

        CancelPendingReconnect();
        var cts = new CancellationTokenSource();
        _reconnectCts = cts;
        _ = ReconnectLaterAsync(cts.Token);
    }

    private void CancelPendingReconnect()
    {
        var cts = _reconnectCts;
        _reconnectCts = null;
        if (cts is null)
            return;
        try { cts.Cancel(); } catch { /* ignore */ }
        cts.Dispose();
    }

    private async Task ReconnectLaterAsync(CancellationToken cancellationToken)
    {
        try
        {
            var delaySec = Math.Clamp(_settings.Current.AprsIs.ReconnectDelaySeconds, 0, 3600);
            if (delaySec > 0)
                await Task.Delay(TimeSpan.FromSeconds(delaySec), cancellationToken).ConfigureAwait(false);

            if (cancellationToken.IsCancellationRequested)
                return;
            if (!IsEnabled || _loginRejected ||
                !_settings.Current.AprsIs.ConnectAutomatically ||
                State != ConnectionState.Disconnected)
                return;

            await ConnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // intentional cancel (disconnect / disable)
        }
        catch
        {
            // ignore; next failure schedules another attempt
        }
    }

    private void HandleServerLine(string line)
    {
        line = line.Trim();
        if (line.Length == 0)
            return;

        // APRS-IS comment / control lines start with '#'.
        if (!line.StartsWith('#'))
            return; // discard traffic packets (RF-only messaging UX)

        // Any server '#' line (keepalive, logresp, error) pulses the APRS-IS stoplight.
        ServerActivity?.Invoke(this, EventArgs.Empty);

        switch (AprsIsServerLine.ClassifyLogResp(line))
        {
            case AprsIsLogRespKind.Unverified:
                _loginRejected = true;
                RaiseError($"APRS-IS: login rejected — {line}");
                _ = DisconnectAsync();
                return;
            case AprsIsLogRespKind.Verified:
                _loginRejected = false;
                _lastIgateSkipError = null;
                if (AprsIsServerLine.TryParseLogRespServer(line, out var site))
                    ConnectedServer = site;
                RaiseDebug($"APRS-IS: # logresp — {line}");
                return;
            case AprsIsLogRespKind.Other:
                RaiseError($"APRS-IS: login response — {line}");
                return;
        }

        if (AprsIsServerLine.LooksLikeServerError(line))
        {
            RaiseError($"APRS-IS: {line}");
            return;
        }

        // Periodic keepalives (# aprsc, …) — activity flash only; do not flood the Log.
        if (AprsIsServerLine.IsPeriodicStatusComment(line))
            return;

        RaiseDebug($"APRS-IS: {line}");
    }

    private void RaiseIgateSkipOnce(string message)
    {
        if (string.Equals(_lastIgateSkipError, message, StringComparison.Ordinal))
            return;
        _lastIgateSkipError = message;
        RaiseError(message);
    }

    private void RaiseError(string message) =>
        ServerError?.Invoke(this, message);

    private void RaiseDebug(string message)
    {
        if (!_settings.Current.AprsIs.LogDebugToHistory)
            return;
        DebugLog?.Invoke(this, message);
    }

    private static string TruncateForLog(string packet)
    {
        var line = packet.TrimEnd('\r', '\n');
        return line.Length <= 120 ? line : line[..117] + "…";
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
