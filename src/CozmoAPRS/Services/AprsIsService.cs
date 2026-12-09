using System.Net.Sockets;
using System.Text;
using CozmoAPRS.Models;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;

namespace CozmoAPRS.Services;

/// <summary>
/// APRS-IS TCP client (port 14580 style).
/// Login, verified # logresp, RF→iGate submits; never feeds IS traffic into the inbox.
/// </summary>
public sealed class AprsIsService : IAprsIsService
{
    /// <summary>Software name/version for the login line (each must be one token, no spaces).</summary>
    public const string ClientName = "CozmoAPRS";
    public const string ClientVersion = "0.3.0";

    private readonly SettingsService _settings;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _reconnectCts;
    private TcpClient? _client;
    private NetworkStream? _stream;
    private Task? _readLoop;
    private int _session;
    private ConnectionState _state = ConnectionState.Disconnected;
    private bool _enabled = true;
    private string? _connectedServer;
    private bool _loginRejected;
    private bool _loginVerified;
    private string? _lastIgateSkipError;
    private string? _lastRxLine;
    private DateTimeOffset _lastRxUtc;
    private DateTimeOffset _connectedUtc;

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
        else if (_settings.Current.AprsIs.ConnectAutomatically && CanAttemptConnect(out _))
            _ = ConnectAsync();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return;

        if (!CanAttemptConnect(out var reason))
        {
            State = ConnectionState.Disconnected;
            if (!string.IsNullOrWhiteSpace(reason))
                RaiseError(reason);
            return;
        }

        var cfg = _settings.Current.AprsIs;
        var callsign = cfg.ResolveLoginCallsign(_settings.Current.Aprs.Callsign);

        // Tear down without CancelPendingReconnect — auto-reconnect calls us with its CTS.
        await TeardownSessionAsync(logDisconnect: false, reason: null).ConfigureAwait(false);
        State = ConnectionState.Connecting;
        _loginRejected = false;
        _loginVerified = false;
        _lastIgateSkipError = null;
        _lastRxLine = null;

        var session = Interlocked.Increment(ref _session);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _runCts = cts;

        try
        {
            var client = new TcpClient();
            // Bidirectional APRS-IS clients must disable Nagle (aprs-is.net).
            client.NoDelay = true;

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, timeout.Token);
            await client.ConnectAsync(cfg.SelectedServer, cfg.ServerPort, linked.Token).ConfigureAwait(false);

            TryEnableTcpKeepAlive(client);

            var stream = client.GetStream();
            _client = client;
            _stream = stream;
            _connectedUtc = UtcTimestamp.Now;

            // Prefer reading the server banner before login (aprs-is.net / N4LLZ).
            var banner = await TryReadLineAsync(stream, TimeSpan.FromSeconds(5), cts.Token)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(banner))
            {
                NoteRx(banner);
                ServerActivity?.Invoke(this, EventArgs.Empty);
                RaiseDebug($"APRS-IS: server banner — {banner.Trim()}");
            }

            // Port 14580 already delivers messages to this login and stations we iGate.
            // Do NOT use r/0/0/1 (1 km around Null Island) — that is not a receive-none policy
            // and is the wrong default for an iGate/messaging client.
            // m/0 needs a known position on the IS; without a gated beacon it does nothing useful.
            // Omitting filter → server default receive policy (messages + gated stations).
            var login =
                $"user {callsign} pass {cfg.Passcode.Trim()} vers {ClientName} {ClientVersion}\r\n";
            RaiseDebug($"APRS-IS: login as {callsign} (filter: port 14580 default)");
            await WriteRawAsync(Encoding.ASCII.GetBytes(login), cts.Token).ConfigureAwait(false);

            ConnectedServer = cfg.SelectedServer;
            // Stay Connecting until # logresp verified — then mark Connected.
            // Do not send application-level client keepalives (APRS-IS protocol: server sends #).
            _readLoop = Task.Run(() => ReadLoopAsync(session, client, stream, cts.Token), cts.Token);
        }
        catch (Exception ex)
        {
            await FailConnectAsync(session, "connect failed — " + ex.Message).ConfigureAwait(false);
        }
    }

    public async Task DisconnectAsync()
    {
        CancelPendingReconnect();
        await TeardownSessionAsync(logDisconnect: true, reason: "local disconnect").ConfigureAwait(false);
    }

    private async Task TeardownSessionAsync(bool logDisconnect, string? reason)
    {
        var wasLive = State is ConnectionState.Connected or ConnectionState.Connecting || _client is not null;
        var server = ConnectedServer;

        // Invalidate any in-flight read loop before cancelling/disposing.
        Interlocked.Increment(ref _session);

        var cts = _runCts;
        _runCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* ignore */ }
            cts.Dispose();
        }

        var loop = _readLoop;
        _readLoop = null;
        DisposeSocketFields();

        if (loop is not null)
        {
            try { await Task.WhenAny(loop, Task.Delay(500)).ConfigureAwait(false); }
            catch { /* ignore */ }
        }

        ConnectedServer = null;
        _loginVerified = false;
        State = ConnectionState.Disconnected;

        if (logDisconnect && wasLive)
        {
            var detail = reason is null ? "disconnected" : $"disconnected — {reason}";
            RaiseDebug(server is null
                ? $"APRS-IS: {detail}"
                : $"APRS-IS: {detail} (was {server})");
        }
    }

    private async Task FailConnectAsync(int session, string reason)
    {
        if (Volatile.Read(ref _session) != session)
            return;

        DisposeSocketFields();
        _readLoop = null;
        ConnectedServer = null;
        _loginVerified = false;
        State = ConnectionState.Disconnected;
        RaiseError($"APRS-IS: {reason}");
        ScheduleReconnect();
        await Task.CompletedTask.ConfigureAwait(false);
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

        if (!_loginVerified || State != ConnectionState.Connected || _stream is null)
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
            // Append qAR,IGATECALL (login callsign). aprsc still forces TCPIP*,qAC when
            // FROMCALL equals the verified login — use a different LoginCallsign SSID so
            // digipeated own-station RF echoes keep path + qAR (see parse_qc.c).
            var igateCall = _settings.Current.AprsIs.ResolveLoginCallsign(
                _settings.Current.Aprs.Callsign);
            var gated = IgateSubmitPolicy.FormatRfIgateSubmitLine(aprsPacket, igateCall);
            if (gated is null)
            {
                RaiseIgateSkipOnce("APRS-IS: iGate skipped — packet not eligible (TCPIP/RFONLY/NOGATE or bad header).");
                return false;
            }

            var line = gated + "\r\n";
            if (line.Length > 512)
            {
                RaiseError("APRS-IS: iGate skipped — packet exceeds 512-byte TNC-2 limit.");
                return false;
            }

            await WriteRawAsync(Encoding.ASCII.GetBytes(line), cancellationToken).ConfigureAwait(false);
            _lastIgateSkipError = null;
            RaiseDebug($"APRS-IS: iGate submit — {TruncateForLog(gated)}");
            return true;
        }
        catch (Exception ex)
        {
            RaiseError($"APRS-IS: iGate write failed — {ex.Message}");
            return false;
        }
    }

    private async Task WriteRawAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var stream = _stream;
            if (stream is null)
                throw new IOException("APRS-IS socket is not open.");
            await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync(
        int session,
        TcpClient client,
        NetworkStream stream,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        var pending = new StringBuilder();
        string endReason = "connection ended";
        var isError = false;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (Volatile.Read(ref _session) != session)
                    return;

                var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    endReason = FormatEofReason();
                    isError = true;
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
            return; // intentional teardown — logged there
        }
        catch (Exception ex)
        {
            endReason = $"read error — {ex.Message}";
            isError = true;
        }

        // If a newer session owns the fields, only dispose our captured socket.
        if (Volatile.Read(ref _session) != session)
        {
            try { stream.Dispose(); } catch { /* ignore */ }
            try { client.Dispose(); } catch { /* ignore */ }
            return;
        }

        var server = ConnectedServer;
        if (ReferenceEquals(_stream, stream))
            _stream = null;
        if (ReferenceEquals(_client, client))
            _client = null;
        _readLoop = null;
        try { stream.Dispose(); } catch { /* ignore */ }
        try { client.Dispose(); } catch { /* ignore */ }

        _loginVerified = false;
        ConnectedServer = null;
        State = ConnectionState.Disconnected;

        if (isError)
            RaiseError($"APRS-IS: {endReason}");
        RaiseDebug(server is null
            ? $"APRS-IS: disconnected — {endReason}"
            : $"APRS-IS: disconnected from {server} — {endReason}");

        ScheduleReconnect();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    private string FormatEofReason()
    {
        var age = _lastRxUtc == default
            ? "no data received"
            : $"last RX {Math.Max(0, (UtcTimestamp.Now - _lastRxUtc).TotalSeconds):0.0}s ago";
        var uptime = _connectedUtc == default
            ? ""
            : $", up {(UtcTimestamp.Now - _connectedUtc).TotalSeconds:0.0}s";
        var last = string.IsNullOrWhiteSpace(_lastRxLine)
            ? "none"
            : TruncateForLog(_lastRxLine);
        // Clients must not send app-level keepalives; server # lines ~every 20s prove liveness.
        // TCP EOF means the server or a middlebox closed — we do not close on # aprsc lines.
        return $"server closed the connection (TCP EOF; {age}{uptime}; last line: {last})";
    }

    /// <summary>
    /// Whether ConnectAsync may open a TCP session (enabled + usable callsign + passcode).
    /// </summary>
    public bool CanAttemptConnect(out string? reason)
    {
        reason = null;
        if (!AprsSettings.IsUsableStationCallsign(_settings.Current.Aprs.Callsign))
        {
            reason = "APRS-IS: set a real callsign in APRS Config before connecting (not blank or N0CALL).";
            return false;
        }

        var loginCall = _settings.Current.AprsIs.ResolveLoginCallsign(_settings.Current.Aprs.Callsign);
        if (!AprsSettings.IsUsableStationCallsign(loginCall))
        {
            reason = "APRS-IS: login callsign is blank or N0CALL — set APRS-IS Login Callsign or APRS Config callsign.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(_settings.Current.AprsIs.Passcode))
        {
            reason = "APRS-IS: passcode is required (login will be rejected without it).";
            return false;
        }

        return true;
    }

    private void ScheduleReconnect()
    {
        if (!IsEnabled || _loginRejected || !_settings.Current.AprsIs.ConnectAutomatically)
            return;
        if (!CanAttemptConnect(out _))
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
                State != ConnectionState.Disconnected ||
                !CanAttemptConnect(out _))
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

        NoteRx(line);

        // APRS-IS comment / control lines start with '#'.
        if (!line.StartsWith('#'))
            return; // discard traffic packets (RF-only messaging UX)

        ServerActivity?.Invoke(this, EventArgs.Empty);

        // Periodic keepalives first — never treat as errors and never disconnect for them.
        if (AprsIsServerLine.IsPeriodicStatusComment(line))
            return;

        switch (AprsIsServerLine.ClassifyLogResp(line))
        {
            case AprsIsLogRespKind.Unverified:
                _loginRejected = true;
                _loginVerified = false;
                RaiseError($"APRS-IS: login rejected — {line}");
                _ = DisconnectAsync();
                return;
            case AprsIsLogRespKind.Verified:
                _loginRejected = false;
                _loginVerified = true;
                _lastIgateSkipError = null;
                if (AprsIsServerLine.TryParseLogRespServer(line, out var site))
                    ConnectedServer = site;
                State = ConnectionState.Connected;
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

        RaiseDebug($"APRS-IS: {line}");
    }

    private void NoteRx(string line)
    {
        _lastRxLine = line;
        _lastRxUtc = UtcTimestamp.Now;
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

    private static void TryEnableTcpKeepAlive(TcpClient client)
    {
        try
        {
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        }
        catch
        {
            // Best-effort; OS defaults still help some NATs.
        }
    }

    /// <summary>Read one CR/LF-terminated line with a timeout; returns null on timeout/EOF.</summary>
    private static async Task<string?> TryReadLineAsync(
        NetworkStream stream,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[1];
        var sb = new StringBuilder();
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, 1), linked.Token).ConfigureAwait(false);
                if (read == 0)
                    return sb.Length == 0 ? null : sb.ToString();

                var c = (char)buffer[0];
                if (c == '\n')
                    return sb.ToString().TrimEnd('\r');
                if (c != '\r')
                    sb.Append(c);

                if (sb.Length > 512)
                    return sb.ToString();
            }
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            return sb.Length == 0 ? null : sb.ToString();
        }
    }

    private void DisposeSocketFields()
    {
        var stream = _stream;
        _stream = null;
        var client = _client;
        _client = null;
        try { stream?.Dispose(); } catch { /* ignore */ }
        try { client?.Dispose(); } catch { /* ignore */ }
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
        _writeLock.Dispose();
    }
}
