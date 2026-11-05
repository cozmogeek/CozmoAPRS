using System.Collections.ObjectModel;
using CozmoAPRS.Models;
using CozmoAPRS.Protocol;

namespace CozmoAPRS.Services;

/// <summary>
/// RF/TNC messaging store and send path.
/// Local TX goes to the TNC only (never directly to APRS-IS).
/// Packets heard on RF via the TNC are shown in the UI and may be RF→iGated,
/// including digipeated/satellite echoes of the user's own traffic.
/// </summary>
public sealed class MessageService
{
    private readonly SettingsService _settings;
    private readonly IKissTncService _tnc;
    private readonly IAprsIsService _aprsIs;
    private int _nextMsgId = 1;

    public ObservableCollection<AprsMessage> Messages { get; } = [];
    public ObservableCollection<AprsBeacon> Beacons { get; } = [];
    public ObservableCollection<string> HistoryLines { get; } = [];

    public event EventHandler? Changed;

    public MessageService(SettingsService settings, IKissTncService tnc, IAprsIsService aprsIs)
    {
        _settings = settings;
        _tnc = tnc;
        _aprsIs = aprsIs;
        _tnc.FrameReceived += OnTncFrameReceived;
    }

    public async Task SendMessageAsync(string toCallsign, string body, CancellationToken cancellationToken = default)
    {
        var from = RequireCallsign();
        toCallsign = toCallsign.Trim().ToUpperInvariant();
        var msgId = (_nextMsgId++ % 100).ToString("00");
        var message = new AprsMessage
        {
            FromCallsign = from,
            ToCallsign = toCallsign,
            Body = body,
            IsOutgoing = true,
            MessageId = msgId,
            TimestampUtc = UtcTimestamp.Now
        };

        // Local TX → TNC/RF only. Never push own local transmit directly to APRS-IS.
        var ax25 = BuildMessageFrame(message);
        await _tnc.SendFrameAsync(ax25, cancellationToken).ConfigureAwait(false);

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            Messages.Add(message);
            AppendHistory(message);
            _settings.RememberCallsign(toCallsign);
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    public async Task SendBeaconAsync(string? comment = null, CancellationToken cancellationToken = default)
    {
        var from = RequireCallsign();
        var path = _settings.Current.Aprs.SelectedPath;
        var location = _settings.Current.Aprs.Location;
        var beacon = new AprsBeacon
        {
            Callsign = from,
            Comment = comment ?? "CozmoAPRS",
            Location = location,
            Path = path,
            IsOutgoing = true,
            TimestampUtc = UtcTimestamp.Now
        };

        // Local TX → TNC/RF only. Own traffic is iGated only if heard again via RF.
        var ax25 = BuildBeaconFrame(beacon);
        await _tnc.SendFrameAsync(ax25, cancellationToken).ConfigureAwait(false);

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            Beacons.Add(beacon);
            HistoryLines.Add($"{beacon.TimestampDisplay}  BEACON  {beacon.Summary}");
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>Inject a sample RF-received message (for UI development / demos).</summary>
    public void IngestRfMessage(AprsMessage message, string? tnc2Packet = null)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var myCall = _settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant();
            if (!string.IsNullOrEmpty(myCall) &&
                CallsignsMatch(message.FromCallsign, myCall) &&
                !string.IsNullOrEmpty(message.MessageId))
            {
                // Digipeated/satellite echo of our own message — mark local TX ack'd; still iGate below.
                var pending = Messages.LastOrDefault(m =>
                    m.IsOutgoing &&
                    string.Equals(m.MessageId, message.MessageId, StringComparison.OrdinalIgnoreCase) &&
                    CallsignsMatch(m.ToCallsign, message.ToCallsign));
                if (pending is not null)
                    pending.Acknowledged = true;
            }

            Messages.Add(message);
            AppendHistory(message);
            Changed?.Invoke(this, EventArgs.Empty);
        });

        if (!string.IsNullOrWhiteSpace(tnc2Packet))
            _ = IgateRfHeardAsync(tnc2Packet);
    }

    public void IngestRfBeacon(AprsBeacon beacon, string? tnc2Packet = null)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            Beacons.Add(beacon);
            HistoryLines.Add($"{beacon.TimestampDisplay}  BEACON  {beacon.Summary}");
            Changed?.Invoke(this, EventArgs.Empty);
        });

        if (!string.IsNullOrWhiteSpace(tnc2Packet))
            _ = IgateRfHeardAsync(tnc2Packet);
    }

    private void OnTncFrameReceived(object? sender, byte[] kissPayload)
    {
        if (!Ax25Codec.TryDecode(kissPayload, out var frame) || frame is null)
            return;

        var info = AprsCodec.Parse(frame.Information);
        var tnc2 = frame.ToTnc2();

        if (info.Kind == AprsInfoKind.Message)
        {
            var msg = AprsCodec.ToMessage(frame, info);
            if (msg is not null)
                IngestRfMessage(msg, tnc2Packet: tnc2);
            return;
        }

        IngestRfBeacon(AprsCodec.ToBeacon(frame, info), tnc2Packet: tnc2);
    }

    /// <summary>
    /// RF→iGate: forward TNC-heard packets (other stations, digipeaters, and our own
    /// RF-echoed traffic) when Enable RF to iGate is on. Never called for local TX.
    /// </summary>
    private async Task IgateRfHeardAsync(string aprsPacket)
    {
        try
        {
            await _aprsIs.IgateRfHeardPacketAsync(aprsPacket).ConfigureAwait(false);
        }
        catch
        {
            // iGate failure must not break RF RX path.
        }
    }

    private string RequireCallsign()
    {
        var from = _settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(from) || !_settings.Current.Aprs.CanTransmit)
            throw new InvalidOperationException("Callsign is required to transmit.");
        return from;
    }

    private byte[] BuildMessageFrame(AprsMessage message)
    {
        var path = Ax25Codec.ParsePath(_settings.Current.Aprs.SelectedPath);
        var info = AprsCodec.BuildMessageInfo(message.ToCallsign, message.Body, message.MessageId);
        // APRS destination for messages is typically APZxxx / APRS software ID; use APRS.
        return Ax25Codec.EncodeUiFrame(
            Ax25Address.Parse("APRS"),
            Ax25Address.Parse(message.FromCallsign),
            path,
            info);
    }

    private byte[] BuildBeaconFrame(AprsBeacon beacon)
    {
        var path = Ax25Codec.ParsePath(beacon.Path ?? _settings.Current.Aprs.SelectedPath);
        var info = AprsCodec.BuildPositionInfo(beacon.Location, beacon.Comment);
        return Ax25Codec.EncodeUiFrame(
            Ax25Address.Parse("APRS"),
            Ax25Address.Parse(beacon.Callsign),
            path,
            info);
    }

    private static bool CallsignsMatch(string a, string b)
    {
        var left = Ax25Address.Parse(a);
        var right = Ax25Address.Parse(b);
        return left.Equals(right);
    }

    private void AppendHistory(AprsMessage message)
    {
        var dir = message.IsOutgoing ? "TX" : "RX";
        HistoryLines.Add(
            $"{message.TimestampDisplay}  {dir}  {message.FromCallsign} > {message.ToCallsign}: {message.Body}");
    }
}
