using System.Collections.ObjectModel;
using CozmoAPRS.Models;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;

namespace CozmoAPRS.Services;

/// <summary>
/// RF/TNC messaging store and send path.
/// Local TX goes to the TNC only (never directly to APRS-IS).
/// Packets heard on RF via the TNC are shown in the UI and may be RF→iGated,
/// including digipeated/satellite echoes of the user's own traffic.
/// Messages / beacons / history are persisted to messages.json.
/// </summary>
public sealed class MessageService
{
    /// <summary>Hard cap for the Log pane (oldest dropped). Keeps overnight RAM in check.</summary>
    public const int MaxLogLines = 500;

    /// <summary>
    /// Cap for auto-trimmed traffic-tree messages (overheard only). Own Sent/Outbox and
    /// messages addressed to the configured callsign are never auto-deleted.
    /// </summary>
    public const int MaxMessages = 500;

    /// <summary>Cap stored beacons (oldest dropped).</summary>
    public const int MaxBeacons = 500;

    private readonly SettingsService _settings;
    private readonly IKissTncService _tnc;
    private readonly IAprsIsService _aprsIs;
    private readonly MessageStoreService _store;
    private readonly object _persistGate = new();
    private readonly object _ackedInboundGate = new();
    private readonly HashSet<string> _ackedInboundKeys = new(StringComparer.Ordinal);
    private int _nextMsgId = 1;
    private bool _loading;
    private bool _dirty;
    /// <summary>Persisted one-time migration gate for <see cref="BackfillDigipeatedFlags"/>.</summary>
    private bool _digipeatedBackfillCompleted;

    public ObservableCollection<AprsMessage> Messages { get; } = [];
    public ObservableCollection<AprsBeacon> Beacons { get; } = [];
    public ObservableCollection<HistoryLineEntry> HistoryLines { get; } = [];

    /// <summary>True when messages.json existed and had at least one record on startup.</summary>
    public bool LoadedFromDisk { get; private set; }

    /// <summary>Raised when persistence may be needed (does not imply a full tree rebuild).</summary>
    public event EventHandler? Changed;

    /// <summary>Raised after the Log collection changes (append / trim / rebuild).</summary>
    public event EventHandler? LogUpdated;

    /// <summary>Raised when a single message or beacon was added (incremental tree upsert).</summary>
    public event EventHandler<object>? ItemAdded;

    /// <summary>Raised when a single message or beacon was dropped by the cap (incremental tree remove).</summary>
    public event EventHandler<object>? ItemRemoved;

    /// <summary>Raised when the traffic set was rebuilt in bulk (delete / load) — full tree rebuild.</summary>
    public event EventHandler? TrafficReset;

    /// <summary>
    /// Raised on the UI thread when any RF packet is heard/ingested (message or beacon,
    /// including digipeated and overheard traffic — for the RX stoplight).
    /// </summary>
    public event EventHandler? RfPacketHeard;

    public MessageService(SettingsService settings, IKissTncService tnc, IAprsIsService aprsIs)
        : this(settings, tnc, aprsIs, new MessageStoreService())
    {
    }

    public MessageService(
        SettingsService settings,
        IKissTncService tnc,
        IAprsIsService aprsIs,
        MessageStoreService store)
    {
        _settings = settings;
        _tnc = tnc;
        _aprsIs = aprsIs;
        _store = store;
        _tnc.FrameReceived += OnTncFrameReceived;
        _tnc.ConnectionFailed += (_, message) => AppendAprsIsHistory(message, HistoryLineKind.AprsIsError);
        _aprsIs.ServerError += (_, message) => AppendAprsIsHistory(message, HistoryLineKind.AprsIsError);
        _aprsIs.DebugLog += (_, message) => AppendAprsIsHistory(message, HistoryLineKind.AprsIsDebug);
        LoadFromDisk();
        Changed += (_, _) => PersistSoon();
    }

    /// <summary>Marks a new app session in the persisted Log (UTC+Z).</summary>
    public void AppendSessionStarted()
    {
        var now = UtcTimestamp.Now;
        HistoryLines.Add(new HistoryLineEntry
        {
            Text = $"{UtcTimestamp.Format(now)}  CozmoAPRS started",
            Kind = HistoryLineKind.Normal,
            TimestampUtc = now
        });
        TrimLog();
        NotifyChanged();
        RaiseLogUpdated();
    }

    public string StoreFilePath => _store.FilePath;

    /// <summary>Append an APRS-IS error (amber) or debug (sky) line to message history.</summary>
    public void AppendAprsIsHistory(string message, HistoryLineKind kind)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;
        if (kind is not (HistoryLineKind.AprsIsError or HistoryLineKind.AprsIsDebug))
            kind = HistoryLineKind.AprsIsError;

        void Apply()
        {
            HistoryLines.Add(new HistoryLineEntry
            {
                Text = $"{UtcTimestamp.NowFormatted()}  {message.Trim()}",
                Kind = kind,
                TimestampUtc = UtcTimestamp.Now
            });
            TrimLog();
            NotifyChanged();
            RaiseLogUpdated();
        }

        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            Apply();
        else
            Avalonia.Threading.Dispatcher.UIThread.Post(Apply);
    }

    /// <summary>Append an APRS-IS diagnostic/error line (amber) to message history.</summary>
    public void AppendAprsIsError(string message) =>
        AppendAprsIsHistory(message, HistoryLineKind.AprsIsError);

    public void LoadFromDisk()
    {
        _loading = true;
        try
        {
            var data = _store.Load();
            Messages.Clear();
            Beacons.Clear();
            HistoryLines.Clear();

            foreach (var msg in data.Messages.OrderBy(m => m.TimestampUtc))
                Messages.Add(msg);
            TrimExcessMessages();
            foreach (var beacon in data.Beacons.OrderBy(b => b.TimestampUtc).TakeLast(MaxBeacons))
                Beacons.Add(beacon);
            foreach (var line in data.HistoryLines.TakeLast(MaxLogLines))
                HistoryLines.Add(line);

            _nextMsgId = Math.Max(1, data.NextMessageId);
            _digipeatedBackfillCompleted = data.DigipeatedBackfillCompleted;
            // Drop ✓ left by older digipeat-echo logic when no matching ackNNNN remains.
            ReconcileAcknowledgedFlags();
            // One-time only: backfill Digipeated from stored own digi echoes for legacy stores.
            var ranDigiMigration = false;
            if (!_digipeatedBackfillCompleted)
            {
                BackfillDigipeatedFlags();
                _digipeatedBackfillCompleted = true;
                ranDigiMigration = true;
            }

            LoadedFromDisk = _store.FileExists &&
                             (Messages.Count > 0 || Beacons.Count > 0 || HistoryLines.Count > 0);
            _dirty = ranDigiMigration;
        }
        finally
        {
            _loading = false;
        }

        if (_dirty)
            SaveToDisk();

        TrafficReset?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Clear <see cref="AprsMessage.Acknowledged"/> on Sent rows that have no matching
    /// inbound <c>ackNNNN</c> from that peer within <see cref="AckCorrelation.Window"/>
    /// (heals digipeat-echo false positives and id-wrap late acks).
    /// </summary>
    public int ReconcileAcknowledgedFlags()
    {
        var myCall = _settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant() ?? string.Empty;
        var cleared = 0;
        foreach (var sent in Messages.Where(m => m.IsOutgoing && m.Acknowledged))
        {
            if (HasMatchingIncomingAck(sent, myCall))
                continue;
            sent.Acknowledged = false;
            cleared++;
        }

        return cleared;
    }

    /// <summary>
    /// One-time migration helper: set <see cref="AprsMessage.Digipeated"/> on Sent rows
    /// that still have a matching own digipeated RF echo in the store (peer + id/body +
    /// <see cref="AckCorrelation.Window"/>). Invoked from <see cref="LoadFromDisk"/> only
    /// when <c>DigipeatedBackfillCompleted</c> is false, then the store flag is persisted
    /// so later starts skip forever. Live echoes still use
    /// <see cref="MarkDigipeatedFromOwnEcho"/>. Does not clear Digipeated if the echo
    /// was later culled.
    /// </summary>
    public int BackfillDigipeatedFlags()
    {
        var myCall = _settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant() ?? string.Empty;
        if (string.IsNullOrEmpty(myCall))
            return 0;

        var marked = 0;
        foreach (var sent in Messages.Where(m => m.IsOutgoing && !m.Digipeated).ToList())
        {
            if (!HasMatchingOwnDigipeatEcho(sent, myCall))
                continue;
            sent.Digipeated = true;
            marked++;
        }

        return marked;
    }

    private bool HasMatchingIncomingAck(AprsMessage sent, string myCall)
    {
        if (string.IsNullOrEmpty(sent.MessageId))
            return false;

        return Messages.Any(a =>
            !a.IsOutgoing &&
            CallsignsMatch(a.FromCallsign, sent.ToCallsign) &&
            (string.IsNullOrEmpty(myCall) || CallsignsMatch(a.ToCallsign, myCall)) &&
            AprsCodec.TryGetAckedMessageId(a.Body, out var ackId) &&
            string.Equals(ackId, sent.MessageId, StringComparison.OrdinalIgnoreCase) &&
            AckCorrelation.FitsWindow(sent.TimestampUtc, a.TimestampUtc));
    }

    private bool HasMatchingOwnDigipeatEcho(AprsMessage sent, string myCall)
    {
        var hasId = !string.IsNullOrWhiteSpace(sent.MessageId);
        var normalizedBody = AprsCodec.SanitizeMessageText(sent.Body);
        return Messages.Any(e =>
            !e.IsOutgoing &&
            CallsignsMatch(e.FromCallsign, myCall) &&
            CallsignsMatch(e.ToCallsign, sent.ToCallsign) &&
            IgateSubmitPolicy.PathHasUsedDigi(e.DigipeaterPath) &&
            AckCorrelation.FitsWindow(sent.TimestampUtc, e.TimestampUtc) &&
            (hasId
                ? string.Equals(e.MessageId, sent.MessageId, StringComparison.OrdinalIgnoreCase)
                : string.IsNullOrWhiteSpace(e.MessageId) &&
                  string.Equals(
                      AprsCodec.SanitizeMessageText(e.Body),
                      normalizedBody,
                      StringComparison.OrdinalIgnoreCase)));
    }

    public void SaveToDisk()
    {
        if (_loading)
            return;

        lock (_persistGate)
        {
            var data = new MessageStoreData
            {
                SchemaVersion = 1,
                NextMessageId = _nextMsgId,
                DigipeatedBackfillCompleted = _digipeatedBackfillCompleted,
                Messages = Messages.ToList(),
                Beacons = Beacons.ToList(),
                HistoryLines = HistoryLines.ToList()
            };
            _store.Save(data);
            _dirty = false;
        }
    }

    /// <summary>
    /// Next outgoing message id (two digits, 00–99) that will be appended as <c>{nn</c>
    /// for ACK correlation. Does not consume the id.
    /// </summary>
    public string PeekNextMessageId() => FormatMessageId(_nextMsgId);

    /// <summary>Allocate the next outgoing message id (advances the counter).</summary>
    public string AllocateMessageId()
    {
        var id = FormatMessageId(_nextMsgId);
        _nextMsgId++;
        return id;
    }

    private static string FormatMessageId(int sequence) => (sequence % 100).ToString("00");

    /// <summary>Send an RF message. Returns the assigned <c>{nn</c> message id (without the brace).</summary>
    public async Task<string> SendMessageAsync(string toCallsign, string body, CancellationToken cancellationToken = default)
    {
        var from = RequireCallsign();
        toCallsign = toCallsign.Trim().ToUpperInvariant();
        body = AprsCodec.SanitizeMessageText(body);
        if (string.IsNullOrWhiteSpace(body))
            throw new InvalidOperationException("Message body is required.");

        var msgId = AllocateMessageId();
        var digiPath = AprsTxPath.Resolve(_settings.Current.Aprs);
        var destination = AprsIdentity.TxDestinationTocall;
        var infoBytes = AprsCodec.BuildMessageInfo(toCallsign, body, msgId);
        var infoText = System.Text.Encoding.ASCII.GetString(infoBytes);
        var rawPacket = string.IsNullOrWhiteSpace(digiPath)
            ? $"{from}>{destination}:{infoText}"
            : $"{from}>{destination},{digiPath}:{infoText}";
        var message = new AprsMessage
        {
            FromCallsign = from,
            ToCallsign = toCallsign,
            Body = body,
            IsOutgoing = true,
            MessageId = msgId,
            DigipeaterPath = digiPath,
            Destination = destination,
            RawPacket = rawPacket,
            TimestampUtc = UtcTimestamp.Now
        };

        // Local TX → TNC/RF only. Never push own local transmit directly to APRS-IS.
        // Digipeater via = APRS Config Path (AX.25 digi addresses).
        var ax25 = BuildMessageFrame(message);
        await _tnc.SendFrameAsync(ax25, cancellationToken).ConfigureAwait(false);

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            AddMessage(message);
            AppendHistory(message);
            _settings.RememberCallsign(toCallsign);
            NotifyChanged();
            ItemAdded?.Invoke(this, message);
        });

        return msgId;
    }

    /// <summary>
    /// Send CQ as an APRS message: To=<c>CQ</c>, body=<c>{CqMessage} @ {Gridsquare}</c>.
    /// Requires callsign, non-empty CQ text, and a valid gridsquare (throws otherwise).
    /// </summary>
    public Task<string> SendCqAsync(CancellationToken cancellationToken = default)
    {
        var aprs = _settings.Current.Aprs;
        if (!aprs.CanTransmit)
            throw new InvalidOperationException("Set your callsign in APRS Config before transmitting.");
        if (string.IsNullOrWhiteSpace(aprs.CqMessage))
            throw new InvalidOperationException("Set a CQ message in APRS Config before sending CQ.");
        if (string.IsNullOrWhiteSpace(aprs.Gridsquare) || !AprsSettings.IsValidGridsquare(aprs.Gridsquare))
            throw new InvalidOperationException("Set a valid 4-character gridsquare in APRS Config before sending CQ.");

        var body = AprsSettings.BuildCqBody(aprs.CqMessage, aprs.Gridsquare);
        if (body.Length > AprsCodec.MessageTextMaxLength)
            body = body[..AprsCodec.MessageTextMaxLength];

        return SendMessageAsync("CQ", body, cancellationToken);
    }

    /// <summary>
    /// True when <paramref name="message"/> is a Direct Inbox RF message addressed to us
    /// with a message id, and is not itself an <c>ack</c>/<c>rej</c>. Does not check the
    /// enable setting or TNC connection.
    /// </summary>
    public bool IsEligibleForAutoAck(AprsMessage message)
    {
        if (message.IsOutgoing)
            return false;
        if (string.IsNullOrWhiteSpace(message.MessageId))
            return false;
        if (AprsCodec.IsAckOrRejectBody(message.Body))
            return false;

        var myCall = _settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(myCall) || !_settings.Current.Aprs.CanTransmit)
            return false;
        if (!CallsignsMatch(message.ToCallsign, myCall))
            return false;
        if (CallsignsMatch(message.FromCallsign, myCall))
            return false;

        return AprsCodec.NormalizeMessageId(message.MessageId).Length > 0;
    }

    /// <summary>
    /// Send one APRS <c>ackNNNN</c> to the sender when Message Acknowledgements are enabled,
    /// the message is Direct Inbox eligible, TNC is connected, and this from+id was not
    /// already acked. Never acks received <c>ack</c>/<c>rej</c> packets. Returns true when
    /// a frame was transmitted.
    /// </summary>
    public async Task<bool> TrySendMessageAckAsync(
        AprsMessage inbound,
        CancellationToken cancellationToken = default)
    {
        if (_loading)
            return false;
        if (!_settings.Current.Aprs.SendMessageAcknowledgements)
            return false;
        if (!IsEligibleForAutoAck(inbound))
            return false;
        if (_tnc.State != ConnectionState.Connected)
            return false;

        var id = AprsCodec.NormalizeMessageId(inbound.MessageId);
        var fromPeer = inbound.FromCallsign.Trim().ToUpperInvariant();
        var key = $"{fromPeer}|{id}";
        lock (_ackedInboundGate)
        {
            if (!_ackedInboundKeys.Add(key))
                return false;
        }

        try
        {
            var from = RequireCallsign();
            var body = AprsCodec.BuildMessageAckBody(id);
            var digiPath = AprsTxPath.Resolve(_settings.Current.Aprs);
            var destination = AprsIdentity.TxDestinationTocall;
            // ACK has no trailing {msgid} of its own — body is ackNNNN.
            var infoBytes = AprsCodec.BuildMessageInfo(fromPeer, body, messageId: null);
            var infoText = System.Text.Encoding.ASCII.GetString(infoBytes);
            var rawPacket = string.IsNullOrWhiteSpace(digiPath)
                ? $"{from}>{destination}:{infoText}"
                : $"{from}>{destination},{digiPath}:{infoText}";
            var ack = new AprsMessage
            {
                FromCallsign = from,
                ToCallsign = fromPeer,
                Body = body,
                IsOutgoing = true,
                MessageId = null,
                DigipeaterPath = digiPath,
                Destination = destination,
                RawPacket = rawPacket,
                TimestampUtc = UtcTimestamp.Now
            };

            var ax25 = BuildMessageFrame(ack);
            await _tnc.SendFrameAsync(ax25, cancellationToken).ConfigureAwait(false);

            RunOnUi(() =>
            {
                AddMessage(ack);
                AppendHistory(ack);
                NotifyChanged();
                ItemAdded?.Invoke(this, ack);
            });

            return true;
        }
        catch (Exception ex)
        {
            AppendAprsIsHistory($"Message ACK to {fromPeer} failed: {ex.Message}", HistoryLineKind.AprsIsError);
            return false;
        }
    }

    public async Task SendBeaconAsync(string? comment = null, CancellationToken cancellationToken = default)
    {
        var from = RequireCallsign();
        var aprs = _settings.Current.Aprs;
        var path = AprsTxPath.Resolve(aprs);
        var location = aprs.Location?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(location))
            throw new InvalidOperationException("Set GPS / Location in APRS Config before sending a beacon.");

        var beaconComment = AprsCodec.SanitizeComment(
            comment ?? (string.IsNullOrWhiteSpace(aprs.BeaconComment) ? "CozmoAPRS" : aprs.BeaconComment));
        if (string.IsNullOrWhiteSpace(beaconComment))
            beaconComment = "CozmoAPRS";
        var destination = AprsIdentity.TxDestinationTocall;
        var infoBytes = AprsCodec.BuildPositionInfo(
            location,
            beaconComment,
            aprs.ResolveSymbolTable(),
            aprs.ResolveSymbolCode());
        var infoText = System.Text.Encoding.ASCII.GetString(infoBytes);
        var rawPacket = string.IsNullOrWhiteSpace(path)
            ? $"{from}>{destination}:{infoText}"
            : $"{from}>{destination},{path}:{infoText}";
        var beacon = new AprsBeacon
        {
            Callsign = from,
            Comment = beaconComment,
            Location = location,
            Path = path,
            Destination = destination,
            RawPacket = rawPacket,
            IsOutgoing = true,
            TimestampUtc = UtcTimestamp.Now
        };

        // Local TX → TNC/RF only. Own traffic is iGated only if heard again via RF.
        // Digipeater via = APRS Config Path (AX.25 digi addresses).
        var ax25 = BuildBeaconFrame(beacon);
        await _tnc.SendFrameAsync(ax25, cancellationToken).ConfigureAwait(false);

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            AddBeacon(beacon);
            AppendBeaconHistory(beacon);
            NotifyChanged();
            ItemAdded?.Invoke(this, beacon);
        });
    }

    /// <summary>Inject an RF-received message (live TNC or demo). Persistence on; iGate only when tnc2Packet set.</summary>
    public void IngestRfMessage(AprsMessage message, string? tnc2Packet = null)
    {
        void Apply()
        {
            // Peer ackNNNN addressed to us → mark matching Outbox/Inbox Sent row acknowledged.
            var ackedOutgoing = MarkAcknowledgedFromIncomingAck(message);
            // Digipeated RF echo of our own TX → yellow ✓ on that Sent row (not a second Inbox row).
            var digipeatedOutgoing = MarkDigipeatedFromOwnEcho(message);

            AddMessage(message);
            var historyEntry = AppendHistory(message);
            NotifyChanged();
            ItemAdded?.Invoke(this, message);
            if (ackedOutgoing is not null)
                ItemAdded?.Invoke(this, ackedOutgoing);
            if (digipeatedOutgoing is not null &&
                !ReferenceEquals(digipeatedOutgoing, ackedOutgoing))
                ItemAdded?.Invoke(this, digipeatedOutgoing);
            RaiseRfPacketHeard();

            // Live RF only: one APRS ack for Direct Inbox messages that carry a msgid.
            if (!_loading)
                _ = TrySendMessageAckAsync(message);

            // Never iGate during reload; only for live TNC-heard packets with a TNC-2 line.
            if (!_loading && !string.IsNullOrWhiteSpace(tnc2Packet))
                _ = IgateRfHeardAsync(
                    tnc2Packet,
                    message.HeardDirect,
                    message.DigipeaterPath,
                    onSuccess: () => MarkIgated(message, historyEntry),
                    sourceCallsign: message.FromCallsign);
        }

        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            Apply();
        else
            Avalonia.Threading.Dispatcher.UIThread.Post(Apply);
    }

    public void IngestRfBeacon(AprsBeacon beacon, string? tnc2Packet = null)
    {
        void Apply()
        {
            AddBeacon(beacon);
            var historyEntry = AppendBeaconHistory(beacon);
            NotifyChanged();
            ItemAdded?.Invoke(this, beacon);
            RaiseRfPacketHeard();

            if (!_loading && !string.IsNullOrWhiteSpace(tnc2Packet))
                _ = IgateRfHeardAsync(
                    tnc2Packet,
                    beacon.HeardDirect,
                    beacon.Path,
                    onSuccess: () => MarkIgated(beacon, historyEntry),
                    sourceCallsign: beacon.Callsign);
        }

        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            Apply();
        else
            Avalonia.Threading.Dispatcher.UIThread.Post(Apply);
    }

    public bool DeleteMessage(AprsMessage message)
    {
        var removed = Messages.Remove(message);
        if (!removed)
        {
            // Reference may differ after rebuild; match by identity fields.
            var match = Messages.FirstOrDefault(m => SameMessage(m, message));
            if (match is null)
                return false;
            Messages.Remove(match);
            message = match;
        }

        RebuildHistoryLines();
        NotifyChanged();
        if (!_loading)
            ItemRemoved?.Invoke(this, message);
        return true;
    }

    public bool DeleteBeacon(AprsBeacon beacon)
    {
        var removed = Beacons.Remove(beacon);
        if (!removed)
        {
            var match = Beacons.FirstOrDefault(b => SameBeacon(b, beacon));
            if (match is null)
                return false;
            Beacons.Remove(match);
            beacon = match;
        }

        RebuildHistoryLines();
        NotifyChanged();
        if (!_loading)
            ItemRemoved?.Invoke(this, beacon);
        return true;
    }

    /// <summary>
    /// Delete an Inbox peer conversation: inbound from <paramref name="otherCallsign"/> to us
    /// and our outgoing replies to that peer.
    /// </summary>
    public int DeleteDirectConversation(string otherCallsign)
    {
        var myCall = _settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant() ?? string.Empty;
        otherCallsign = otherCallsign.Trim().ToUpperInvariant();
        var count = RemoveMessages(m =>
        {
            if (string.Equals(m.ToCallsign, "CQ", StringComparison.OrdinalIgnoreCase))
                return false;

            // Our replies to this peer.
            if (m.IsOutgoing && CallsignsMatch(m.ToCallsign, otherCallsign))
                return true;

            // Inbound Direct-to-me from this peer.
            if (!m.IsOutgoing)
            {
                if (string.IsNullOrEmpty(myCall))
                    return CallsignsMatch(m.FromCallsign, otherCallsign);

                return CallsignsMatch(m.ToCallsign, myCall) &&
                       CallsignsMatch(m.FromCallsign, otherCallsign) &&
                       !CallsignsMatch(m.FromCallsign, myCall);
            }

            return false;
        });
        if (count > 0)
        {
            RebuildHistoryLines();
            NotifyChanged();
            RaiseTrafficReset();
        }
        return count;
    }

    /// <summary>
    /// Delete overheard Messages-tree traffic for a thread key ("CALLA & CALLB").
    /// Does not remove Outbox/Sent (<see cref="AprsMessage.IsOutgoing"/>).
    /// </summary>
    public int DeleteThread(string threadKey)
    {
        var count = RemoveMessages(m =>
            !m.IsOutgoing &&
            string.Equals(AprsMessage.ThreadKey(m.FromCallsign, m.ToCallsign), threadKey, StringComparison.OrdinalIgnoreCase));
        if (count > 0)
        {
            RebuildHistoryLines();
            NotifyChanged();
            RaiseTrafficReset();
        }
        return count;
    }

    /// <summary>Delete all outgoing messages addressed to a callsign (Outbox node).</summary>
    public int DeleteOutboxForCallsign(string toCallsign)
    {
        toCallsign = toCallsign.Trim().ToUpperInvariant();
        var count = RemoveMessages(m => m.IsOutgoing && CallsignsMatch(m.ToCallsign, toCallsign));
        if (count > 0)
        {
            RebuildHistoryLines();
            NotifyChanged();
            RaiseTrafficReset();
        }
        return count;
    }

    /// <summary>
    /// Delete CQ-section traffic: messages addressed to CQ, plus beacons whose comment
    /// contains <c>CQ</c> (they also appear under the CQ tree).
    /// </summary>
    public int DeleteCqMessages()
    {
        var count = RemoveMessages(m =>
            string.Equals(m.ToCallsign, "CQ", StringComparison.OrdinalIgnoreCase));
        count += RemoveBeacons(b => b.MentionsCq);
        if (count > 0)
        {
            RebuildHistoryLines();
            NotifyChanged();
            RaiseTrafficReset();
        }
        return count;
    }

    /// <summary>Delete all beacons from a callsign node.</summary>
    public int DeleteBeaconsForCallsign(string callsign)
    {
        callsign = callsign.Trim().ToUpperInvariant();
        var doomed = Beacons.Where(b => CallsignsMatch(b.Callsign, callsign)).ToList();
        foreach (var b in doomed)
            Beacons.Remove(b);
        if (doomed.Count > 0)
        {
            RebuildHistoryLines();
            NotifyChanged();
            RaiseTrafficReset();
        }
        return doomed.Count;
    }

    /// <summary>
    /// Delete overheard messages and beacons that were never successfully iGated.
    /// Never removes Direct Inbox or Outbox/Sent (<see cref="IsRetentionProtected"/>),
    /// nor the operator's own TX beacons (<see cref="AprsBeacon.IsOutgoing"/>).
    /// </summary>
    public int CleanupNonIgatedMessages() =>
        CleanupTraffic(m => !m.WasIgated, b => !b.WasIgated);

    /// <summary>
    /// Delete overheard messages and beacons that were not heard direct (empty digi path).
    /// Never removes Direct Inbox or Outbox/Sent (<see cref="IsRetentionProtected"/>),
    /// nor the operator's own TX beacons (<see cref="AprsBeacon.IsOutgoing"/>).
    /// </summary>
    public int CleanupNotDirectlyHeardMessages() =>
        CleanupTraffic(m => !m.HeardDirect, b => !b.HeardDirect);

    /// <summary>
    /// Delete all overheard messages and beacons. Never removes Direct Inbox or Outbox/Sent
    /// (<see cref="IsRetentionProtected"/>), nor the operator's own TX beacons.
    /// </summary>
    public int CleanupAllUnprotectedMessages() =>
        CleanupTraffic(_ => true, _ => true);

    /// <summary>Delete every beacon (including own TX).</summary>
    public int CleanupAllBeacons()
    {
        var removed = RemoveBeacons(_ => true);
        if (removed > 0)
        {
            RebuildHistoryLines();
            NotifyChanged();
            RaiseTrafficReset();
        }
        return removed;
    }

    /// <summary>
    /// Delete messages that are neither to nor from the configured callsign
    /// (keeps Direct Inbox, Outbox/Sent, and RF echoes of own TX).
    /// </summary>
    public int CleanupMessagesNotInvolvingSelf()
    {
        var removed = RemoveMessages(m => !InvolvesOwnCallsign(m));
        if (removed > 0)
        {
            RebuildHistoryLines();
            NotifyChanged();
            RaiseTrafficReset();
        }
        return removed;
    }

    /// <summary>
    /// Delete beacons older than <paramref name="maxAge"/> (UTC).
    /// <paramref name="utcNow"/> is for tests; defaults to <see cref="UtcTimestamp.Now"/>.
    /// </summary>
    public int CleanupBeaconsOlderThan(TimeSpan maxAge, DateTimeOffset? utcNow = null)
    {
        if (maxAge < TimeSpan.Zero)
            maxAge = TimeSpan.Zero;

        var now = utcNow ?? UtcTimestamp.Now;
        var cutoff = now - maxAge;
        var removed = RemoveBeacons(b => b.TimestampUtc < cutoff);
        if (removed > 0)
        {
            RebuildHistoryLines();
            NotifyChanged();
            RaiseTrafficReset();
        }
        return removed;
    }

    /// <summary>True when the message is to or from our configured callsign (or local TX).</summary>
    public bool InvolvesOwnCallsign(AprsMessage message)
    {
        if (message.IsOutgoing)
            return true;

        var myCall = _settings.Current.Aprs.Callsign?.Trim();
        if (string.IsNullOrEmpty(myCall))
            return false;

        return CallsignsMatch(message.FromCallsign, myCall) ||
               CallsignsMatch(message.ToCallsign, myCall);
    }

    /// <summary>
    /// Distinct digipeater callsigns currently present in message/beacon paths
    /// (normalized: uppercase, trailing <c>*</c> stripped), sorted.
    /// </summary>
    public IReadOnlyList<string> ListDigipeaterPathsInStore()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in Messages)
        {
            foreach (var token in IgateSubmitPolicy.ParsePathTokens(m.DigipeaterPath))
                set.Add(token);
        }

        foreach (var b in Beacons)
        {
            foreach (var token in IgateSubmitPolicy.ParsePathTokens(b.Path))
                set.Add(token);
        }

        return set.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Delete messages and beacons whose digipeater path contains <paramref name="digipeater"/>
    /// (normalized token match, e.g. <c>WIDE1-1*</c> matches <c>WIDE1-1</c>).
    /// </summary>
    public int CleanupByDigipeater(string? digipeater)
    {
        var digi = IgateSubmitPolicy.NormalizeCallToken(digipeater ?? string.Empty);
        if (digi.Length == 0)
            return 0;

        var removed = RemoveMessages(m => PathContainsDigi(m.DigipeaterPath, digi));
        removed += RemoveBeacons(b => PathContainsDigi(b.Path, digi));
        if (removed > 0)
        {
            RebuildHistoryLines();
            NotifyChanged();
            RaiseTrafficReset();
        }
        return removed;
    }

    private static bool PathContainsDigi(string? path, string digiNormalized) =>
        IgateSubmitPolicy.ParsePathTokens(path)
            .Any(t => string.Equals(t, digiNormalized, StringComparison.OrdinalIgnoreCase));

    private int CleanupTraffic(Func<AprsMessage, bool> matchMessage, Func<AprsBeacon, bool> matchBeacon)
    {
        var removed = RemoveMessages(m => !IsRetentionProtected(m) && matchMessage(m));
        removed += RemoveBeacons(b => !b.IsOutgoing && matchBeacon(b));
        if (removed > 0)
        {
            RebuildHistoryLines();
            NotifyChanged();
            RaiseTrafficReset();
        }
        return removed;
    }

    private int RemoveMessages(Func<AprsMessage, bool> predicate)
    {
        var doomed = Messages.Where(predicate).ToList();
        foreach (var m in doomed)
            Messages.Remove(m);
        return doomed.Count;
    }

    private int RemoveBeacons(Func<AprsBeacon, bool> predicate)
    {
        var doomed = Beacons.Where(predicate).ToList();
        foreach (var b in doomed)
            Beacons.Remove(b);
        return doomed.Count;
    }

    private void RebuildHistoryLines()
    {
        HistoryLines.Clear();
        var entries = new List<HistoryLineEntry>();
        foreach (var message in Messages)
            entries.Add(CreateMessageHistoryEntry(message));

        foreach (var beacon in Beacons)
            entries.Add(CreateBeaconHistoryEntry(beacon));

        foreach (var entry in entries.OrderBy(e => e.TimestampUtc).TakeLast(MaxLogLines))
            HistoryLines.Add(entry);

        RaiseLogUpdated();
    }

    private void AddMessage(AprsMessage message)
    {
        Messages.Add(message);
        TrimExcessMessages();
    }

    /// <summary>
    /// Drop oldest overheard messages until under <see cref="MaxMessages"/>.
    /// Never auto-removes Outbox/Sent (<see cref="AprsMessage.IsOutgoing"/>) or Direct Inbox
    /// messages addressed to the configured callsign — those leave only via user Delete.
    /// </summary>
    private void TrimExcessMessages()
    {
        while (Messages.Count > MaxMessages)
        {
            // List is chronological (append-only); first unprotected entry is the oldest cullable.
            AprsMessage? victim = null;
            foreach (var m in Messages)
            {
                if (!IsRetentionProtected(m))
                {
                    victim = m;
                    break;
                }
            }

            if (victim is null)
                break; // only protected messages remain — allow Count > MaxMessages

            Messages.Remove(victim);
            if (!_loading)
                ItemRemoved?.Invoke(this, victim);
        }
    }

    /// <summary>
    /// True for messages that must stay until the user deletes them:
    /// own TX (Outbox/Sent) and traffic addressed to our callsign (Direct Inbox).
    /// </summary>
    public bool IsRetentionProtected(AprsMessage message)
    {
        if (message.IsOutgoing)
            return true;

        var myCall = _settings.Current.Aprs.Callsign?.Trim();
        if (string.IsNullOrEmpty(myCall))
            return false;

        return CallsignsMatch(message.ToCallsign, myCall);
    }

    private void AddBeacon(AprsBeacon beacon)
    {
        Beacons.Add(beacon);
        while (Beacons.Count > MaxBeacons)
        {
            var oldest = Beacons[0];
            Beacons.RemoveAt(0);
            if (!_loading)
                ItemRemoved?.Invoke(this, oldest);
        }
    }

    private void TrimLog()
    {
        while (HistoryLines.Count > MaxLogLines)
            HistoryLines.RemoveAt(0);
    }

    private void RaiseLogUpdated()
    {
        if (!_loading)
            LogUpdated?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseTrafficReset()
    {
        if (!_loading)
            TrafficReset?.Invoke(this, EventArgs.Empty);
    }

    private static bool SameMessage(AprsMessage a, AprsMessage b) =>
        a.TimestampUtc == b.TimestampUtc &&
        string.Equals(a.FromCallsign, b.FromCallsign, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(a.ToCallsign, b.ToCallsign, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(a.Body, b.Body, StringComparison.Ordinal) &&
        string.Equals(a.MessageId, b.MessageId, StringComparison.OrdinalIgnoreCase) &&
        a.IsOutgoing == b.IsOutgoing;

    private static bool SameBeacon(AprsBeacon a, AprsBeacon b) =>
        a.TimestampUtc == b.TimestampUtc &&
        string.Equals(a.Callsign, b.Callsign, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(a.Comment, b.Comment, StringComparison.Ordinal) &&
        string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase) &&
        a.IsOutgoing == b.IsOutgoing;

    private void RaiseRfPacketHeard() => RfPacketHeard?.Invoke(this, EventArgs.Empty);

    private void OnTncFrameReceived(object? sender, byte[] kissPayload)
    {
        if (!Ax25Codec.TryDecode(kissPayload, out var frame) || frame is null)
            return;

        var info = AprsCodec.Parse(frame.Information);
        var tnc2 = frame.ToTnc2();

        // Any decoded RF frame from the TNC pulses RX — including digipeated / not-to-me traffic.
        // Ingest paths also raise for demo/injected packets; avoid double-pulse here by only
        // raising when ingest cannot (malformed message info).
        if (info.Kind == AprsInfoKind.Message)
        {
            var msg = AprsCodec.ToMessage(frame, info);
            if (msg is not null)
                IngestRfMessage(msg, tnc2Packet: tnc2);
            else
                RaiseRfPacketHeard();
            return;
        }

        IngestRfBeacon(AprsCodec.ToBeacon(frame, info), tnc2Packet: tnc2);
    }

    /// <summary>
    /// RF→iGate: forward TNC-heard packets when Enable RF to iGate is on and the
    /// configured <see cref="Models.Settings.IgateSubmitMode"/> allows this path.
    /// Applies equally to messages and beacons (compressed / Mic-E / uncompressed).
    /// Never called for local TX.
    /// </summary>
    private async Task IgateRfHeardAsync(
        string aprsPacket,
        bool heardDirect,
        string? digipeaterPath,
        Action? onSuccess = null,
        string? sourceCallsign = null)
    {
        try
        {
            var cfg = _settings.Current.AprsIs;
            // Prefer TNC-2 parse so used/unused digi '*' and ISS source callsigns
            // (RS0ISS>…,SGATE / …,RS0ISS*:) are matched for beacons and messages alike.
            if (!IgateSubmitPolicy.AllowsPacket(
                    cfg.IgateSubmitMode,
                    aprsPacket,
                    cfg.AllowedIgateDigipeaters,
                    heardDirectFallback: heardDirect,
                    digipeaterPathFallback: digipeaterPath,
                    sourceCallsignFallback: sourceCallsign))
            {
                return;
            }

            if (await _aprsIs.IgateRfHeardPacketAsync(aprsPacket).ConfigureAwait(false))
                onSuccess?.Invoke();
        }
        catch
        {
            // iGate failure must not break RF RX path.
        }
    }

    private static string TruncatePacket(string packet)
    {
        var line = packet.TrimEnd('\r', '\n');
        return line.Length <= 100 ? line : line[..97] + "…";
    }

    private void MarkIgated(AprsMessage message, HistoryLineEntry? historyEntry)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            message.WasIgated = true;
            if (historyEntry is not null && historyEntry.Kind != HistoryLineKind.OwnSent)
                historyEntry.Kind = HistoryLineKind.Igated;
            // Persist + refresh Log colors (single SelectableTextBlock rebuilds on LogUpdated).
            NotifyChanged();
            RaiseLogUpdated();
        });
    }

    private void MarkIgated(AprsBeacon beacon, HistoryLineEntry? historyEntry)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            beacon.WasIgated = true;
            if (historyEntry is not null && historyEntry.Kind != HistoryLineKind.OwnSent)
                historyEntry.Kind = HistoryLineKind.Igated;
            NotifyChanged();
            RaiseLogUpdated();
        });
    }

    private string RequireCallsign()
    {
        var from = _settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(from) || !_settings.Current.Aprs.CanTransmit)
            throw new InvalidOperationException("Callsign is required to transmit.");
        return from;
    }

    /// <summary>
    /// If <paramref name="inbound"/> is <c>ackNNNN</c> to our callsign, mark the matching
    /// outgoing message as <see cref="AprsMessage.Acknowledged"/>.
    /// Match: peer callsign + message id + ack heard at/after send and within
    /// <see cref="AckCorrelation.Window"/> (prefer newest unacked Sent in that window).
    /// Returns that outgoing message when newly marked (for UI refresh).
    /// </summary>
    public AprsMessage? MarkAcknowledgedFromIncomingAck(AprsMessage inbound)
    {
        var myCall = _settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant();
        if (inbound.IsOutgoing)
            return null;
        if (string.IsNullOrEmpty(myCall))
            return null;
        if (!CallsignsMatch(inbound.ToCallsign, myCall))
            return null;
        if (!AprsCodec.TryGetAckedMessageId(inbound.Body, out var ackId))
            return null;

        var pending = FindOutgoingForIncomingAck(inbound.FromCallsign, ackId, inbound.TimestampUtc);
        if (pending is null)
            return null;

        pending.Acknowledged = true;
        return pending;
    }

    /// <summary>
    /// If <paramref name="inbound"/> is a digipeated RF echo of our own TX
    /// (<c>From=me</c>, used digi in path), mark the matching Sent row
    /// <see cref="AprsMessage.Digipeated"/>. Does not create an Inbox inbound row.
    /// Match: peer (To) + message id (or body when no id) + hear time within
    /// <see cref="AckCorrelation.Window"/> (prefer newest not-yet-digipeated Sent).
    /// </summary>
    public AprsMessage? MarkDigipeatedFromOwnEcho(AprsMessage inbound)
    {
        var myCall = _settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant();
        if (inbound.IsOutgoing)
            return null;
        if (string.IsNullOrEmpty(myCall))
            return null;
        if (!CallsignsMatch(inbound.FromCallsign, myCall))
            return null;
        if (!IgateSubmitPolicy.PathHasUsedDigi(inbound.DigipeaterPath))
            return null;

        var pending = FindOutgoingForOwnDigipeatEcho(
            inbound.ToCallsign,
            inbound.MessageId,
            inbound.Body,
            inbound.TimestampUtc);
        if (pending is null)
            return null;

        pending.Digipeated = true;
        return pending;
    }

    /// <summary>
    /// Newest unacked Sent to <paramref name="peerCallsign"/> with <paramref name="messageId"/>
    /// whose send time fits <see cref="AckCorrelation.Window"/> relative to
    /// <paramref name="ackHeardAt"/>.
    /// </summary>
    public AprsMessage? FindOutgoingForIncomingAck(
        string peerCallsign,
        string messageId,
        DateTimeOffset ackHeardAt)
    {
        return Messages
            .Where(m =>
                m.IsOutgoing &&
                !m.Acknowledged &&
                string.Equals(m.MessageId, messageId, StringComparison.OrdinalIgnoreCase) &&
                CallsignsMatch(m.ToCallsign, peerCallsign) &&
                AckCorrelation.FitsWindow(m.TimestampUtc, ackHeardAt))
            .OrderByDescending(m => m.TimestampUtc)
            .FirstOrDefault();
    }

    /// <summary>
    /// Newest not-yet-digipeated Sent to <paramref name="peerCallsign"/> matching
    /// <paramref name="messageId"/> (or <paramref name="body"/> when id missing) within
    /// <see cref="AckCorrelation.Window"/> of <paramref name="echoHeardAt"/>.
    /// </summary>
    public AprsMessage? FindOutgoingForOwnDigipeatEcho(
        string peerCallsign,
        string? messageId,
        string body,
        DateTimeOffset echoHeardAt)
    {
        var hasId = !string.IsNullOrWhiteSpace(messageId);
        var normalizedBody = AprsCodec.SanitizeMessageText(body);
        return Messages
            .Where(m =>
                m.IsOutgoing &&
                !m.Digipeated &&
                CallsignsMatch(m.ToCallsign, peerCallsign) &&
                AckCorrelation.FitsWindow(m.TimestampUtc, echoHeardAt) &&
                (hasId
                    ? string.Equals(m.MessageId, messageId, StringComparison.OrdinalIgnoreCase)
                    : string.IsNullOrWhiteSpace(m.MessageId) &&
                      string.Equals(
                          AprsCodec.SanitizeMessageText(m.Body),
                          normalizedBody,
                          StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(m => m.TimestampUtc)
            .FirstOrDefault();
    }

    /// <summary>
    /// Prefer the Avalonia UI thread; fall back to inline when no dispatcher is available (unit tests).
    /// </summary>
    private static void RunOnUi(Action action)
    {
        try
        {
            var ui = Avalonia.Threading.Dispatcher.UIThread;
            if (ui.CheckAccess())
                action();
            else
                ui.Post(action);
        }
        catch
        {
            action();
        }
    }

    private byte[] BuildMessageFrame(AprsMessage message)
    {
        var digis = Ax25Codec.ParsePath(
            string.IsNullOrWhiteSpace(message.DigipeaterPath)
                ? AprsTxPath.Resolve(_settings.Current.Aprs)
                : message.DigipeaterPath);
        var info = AprsCodec.BuildMessageInfo(message.ToCallsign, message.Body, message.MessageId);
        var dest = string.IsNullOrWhiteSpace(message.Destination)
            ? AprsIdentity.TxDestinationTocall
            : message.Destination.Trim();
        return Ax25Codec.EncodeUiFrame(
            Ax25Address.Parse(dest),
            Ax25Address.Parse(message.FromCallsign),
            digis,
            info);
    }

    private byte[] BuildBeaconFrame(AprsBeacon beacon)
    {
        var digis = Ax25Codec.ParsePath(
            string.IsNullOrWhiteSpace(beacon.Path)
                ? AprsTxPath.Resolve(_settings.Current.Aprs)
                : beacon.Path);
        var aprs = _settings.Current.Aprs;
        var info = AprsCodec.BuildPositionInfo(
            beacon.Location,
            beacon.Comment,
            aprs.ResolveSymbolTable(),
            aprs.ResolveSymbolCode());
        var dest = string.IsNullOrWhiteSpace(beacon.Destination)
            ? AprsIdentity.TxDestinationTocall
            : beacon.Destination.Trim();
        return Ax25Codec.EncodeUiFrame(
            Ax25Address.Parse(dest),
            Ax25Address.Parse(beacon.Callsign),
            digis,
            info);
    }

    private static bool CallsignsMatch(string a, string b)
    {
        var left = Ax25Address.Parse(a);
        var right = Ax25Address.Parse(b);
        return left.Equals(right);
    }

    private HistoryLineEntry AppendHistory(AprsMessage message)
    {
        var entry = CreateMessageHistoryEntry(message);
        HistoryLines.Add(entry);
        TrimLog();
        RaiseLogUpdated();
        return entry;
    }

    private HistoryLineEntry AppendBeaconHistory(AprsBeacon beacon)
    {
        var entry = CreateBeaconHistoryEntry(beacon);
        HistoryLines.Add(entry);
        TrimLog();
        RaiseLogUpdated();
        return entry;
    }

    private static HistoryLineEntry CreateMessageHistoryEntry(AprsMessage message)
    {
        var dir = message.IsOutgoing ? "TX" : "RX";
        var kind = message.IsOutgoing
            ? HistoryLineKind.OwnSent
            : message.WasIgated ? HistoryLineKind.Igated : HistoryLineKind.Normal;
        return new HistoryLineEntry
        {
            Text = message.IsOutgoing && !string.IsNullOrWhiteSpace(message.DigipeaterPath)
                ? $"{message.TimestampDisplay}  {dir}  {message.FromCallsign}>{message.ToCallsign} via {message.DigipeaterPath}: {message.Body}"
                : $"{message.TimestampDisplay}  {dir}  {message.FromCallsign} > {message.ToCallsign}: {message.Body}",
            Kind = kind,
            TimestampUtc = message.TimestampUtc
        };
    }

    private static HistoryLineEntry CreateBeaconHistoryEntry(AprsBeacon beacon)
    {
        var kind = beacon.IsOutgoing
            ? HistoryLineKind.OwnSent
            : beacon.WasIgated ? HistoryLineKind.Igated : HistoryLineKind.Normal;
        return new HistoryLineEntry
        {
            Text = beacon.IsOutgoing && !string.IsNullOrWhiteSpace(beacon.Path)
                ? $"{beacon.TimestampDisplay}  BEACON  via {beacon.Path}  {beacon.Summary}"
                : $"{beacon.TimestampDisplay}  BEACON  {beacon.Summary}",
            Kind = kind,
            TimestampUtc = beacon.TimestampUtc
        };
    }

    private void NotifyChanged()
    {
        if (_loading)
            return;
        _dirty = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void PersistSoon()
    {
        if (_loading || !_dirty)
            return;

        // Persist on UI thread after collection mutations settle.
        Avalonia.Threading.Dispatcher.UIThread.Post(SaveToDisk, Avalonia.Threading.DispatcherPriority.Background);
    }
}
