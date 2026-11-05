using System.Collections.ObjectModel;
using System.Text;
using CozmoAPRS.Models;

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
        var packet = BuildMessagePacket(message);
        await _tnc.SendFrameAsync(Encoding.ASCII.GetBytes(packet), cancellationToken).ConfigureAwait(false);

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
        var packet = BuildBeaconPacket(beacon);
        await _tnc.SendFrameAsync(Encoding.ASCII.GetBytes(packet), cancellationToken).ConfigureAwait(false);

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            Beacons.Add(beacon);
            HistoryLines.Add($"{beacon.TimestampDisplay}  BEACON  {beacon.Summary}");
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>Inject a sample RF-received message (for UI development / demos).</summary>
    public void IngestRfMessage(AprsMessage message, string? rawPacket = null)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var myCall = _settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant();
            if (!string.IsNullOrEmpty(myCall) &&
                string.Equals(message.FromCallsign, myCall, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrEmpty(message.MessageId))
            {
                // Digipeated/satellite echo of our own message — mark local TX ack'd, still iGate below.
                var pending = Messages.LastOrDefault(m =>
                    m.IsOutgoing &&
                    string.Equals(m.MessageId, message.MessageId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(m.ToCallsign, message.ToCallsign, StringComparison.OrdinalIgnoreCase));
                if (pending is not null)
                    pending.Acknowledged = true;
            }

            Messages.Add(message);
            AppendHistory(message);
            Changed?.Invoke(this, EventArgs.Empty);
        });

        if (!string.IsNullOrWhiteSpace(rawPacket))
            _ = IgateRfHeardAsync(rawPacket);
    }

    public void IngestRfBeacon(AprsBeacon beacon, string? rawPacket = null)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            Beacons.Add(beacon);
            HistoryLines.Add($"{beacon.TimestampDisplay}  BEACON  {beacon.Summary}");
            Changed?.Invoke(this, EventArgs.Empty);
        });

        if (!string.IsNullOrWhiteSpace(rawPacket))
            _ = IgateRfHeardAsync(rawPacket);
    }

    private void OnTncFrameReceived(object? sender, byte[] frame)
    {
        // v1 scaffold: treat printable ASCII payloads that look like APRS text as RF traffic.
        // Full AX.25 decode is a follow-up.
        string text;
        try
        {
            text = Encoding.ASCII.GetString(frame);
        }
        catch
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
            return;

        // Very light stub parse: "FROM>TO,PATH:payload"
        var colon = text.IndexOf(':');
        var gt = text.IndexOf('>');
        if (gt <= 0 || colon <= gt)
            return;

        var from = text[..gt].Trim().ToUpperInvariant();
        var destAndPath = text[(gt + 1)..colon];
        var payload = text[(colon + 1)..];

        if (payload.StartsWith(':'))
        {
            // APRS message format ::ADDRESSEE:text{msgid
            var msg = ParseMessagePayload(from, payload);
            if (msg is not null)
                IngestRfMessage(msg, rawPacket: text);
        }
        else
        {
            IngestRfBeacon(new AprsBeacon
            {
                Callsign = from,
                Comment = payload.Length > 80 ? payload[..80] : payload,
                Path = destAndPath,
                IsOutgoing = false,
                TimestampUtc = UtcTimestamp.Now
            }, rawPacket: text);
        }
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

    private static AprsMessage? ParseMessagePayload(string from, string payload)
    {
        // :ADDRESSEE :text{id
        if (payload.Length < 11 || payload[0] != ':')
            return null;

        var addressee = payload[1..10].Trim().ToUpperInvariant();
        if (payload[10] != ':')
            return null;

        var rest = payload[11..];
        string? msgId = null;
        var brace = rest.LastIndexOf('{');
        if (brace >= 0)
        {
            msgId = rest[(brace + 1)..];
            rest = rest[..brace];
        }

        return new AprsMessage
        {
            FromCallsign = from,
            ToCallsign = addressee,
            Body = rest,
            MessageId = msgId,
            IsOutgoing = false,
            TimestampUtc = UtcTimestamp.Now
        };
    }

    private string BuildMessagePacket(AprsMessage message)
    {
        var path = _settings.Current.Aprs.SelectedPath;
        var addressee = message.ToCallsign.PadRight(9);
        var idPart = message.MessageId is null ? string.Empty : "{" + message.MessageId;
        return $"{message.FromCallsign}>APRS,{path}::{addressee}:{message.Body}{idPart}";
    }

    private static string BuildBeaconPacket(AprsBeacon beacon)
    {
        var path = string.IsNullOrWhiteSpace(beacon.Path) ? "WIDE1-1" : beacon.Path;
        var loc = string.IsNullOrWhiteSpace(beacon.Location) ? "0000.00N\\00000.00E-" : beacon.Location;
        var comment = beacon.Comment ?? string.Empty;
        return $"{beacon.Callsign}>APRS,{path}:={loc}{comment}";
    }

    private void AppendHistory(AprsMessage message)
    {
        var dir = message.IsOutgoing ? "TX" : "RX";
        HistoryLines.Add(
            $"{message.TimestampDisplay}  {dir}  {message.FromCallsign} > {message.ToCallsign}: {message.Body}");
    }
}
