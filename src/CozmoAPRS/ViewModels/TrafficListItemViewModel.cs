using Avalonia.Media;
using CozmoAPRS.Models;
using CozmoAPRS.Protocol;

namespace CozmoAPRS.ViewModels;

/// <summary>One row in the conversation / beacon list above the detail pane.</summary>
public sealed class TrafficListItemViewModel
{
    private static readonly IBrush AckGreen = new SolidColorBrush(Color.Parse("#22C55E"));
    private static readonly IBrush DigipeatedYellow = new SolidColorBrush(Color.Parse("#EAB308"));

    public required DateTimeOffset TimestampUtc { get; init; }
    public string TimeDisplay { get; init; } = string.Empty;
    public string From { get; init; } = string.Empty;
    public string To { get; init; } = string.Empty;
    public string Direction { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public string AckMark { get; init; } = string.Empty;
    public string? AckToolTip { get; init; }
    /// <summary>Green when acked; yellow when digipeated but unacked; null when no mark.</summary>
    public IBrush? AckMarkForeground { get; init; }
    /// <summary>Stable status key for tests: "", "digipeated", or "acknowledged".</summary>
    public string AckMarkKind { get; init; } = string.Empty;
    public string Direct { get; init; } = string.Empty;
    public string Igated { get; init; } = string.Empty;
    public required object Payload { get; init; }

    /// <summary>True for Outbox/Sent rows — enables Re-send context menu.</summary>
    public bool IsOutgoingMessage => Payload is AprsMessage { IsOutgoing: true };

    public static TrafficListItemViewModel FromMessage(AprsMessage message)
    {
        var (mark, tip, kind, brush) = ResolveSentMark(message);
        return new TrafficListItemViewModel
        {
            TimestampUtc = message.TimestampUtc,
            TimeDisplay = message.TimestampDisplay,
            From = message.FromCallsign,
            To = message.ToCallsign.Trim(),
            Direction = message.IsOutgoing ? "TX" : "RX",
            // Single-line list: strip CR/LF left in older stored ack/message bodies.
            Body = NormalizeListBody(message.Body),
            AckMark = mark,
            AckToolTip = tip,
            AckMarkKind = kind,
            AckMarkForeground = brush,
            Direct = !message.IsOutgoing && message.HeardDirect ? "Y" : "",
            Igated = message.WasIgated ? "Y" : "",
            Payload = message
        };
    }

    /// <summary>
    /// Sent-row checkmark: green ✓ when acked (wins); yellow ✓ when digipeated-only;
    /// blank otherwise. Digipeated own RF echoes never become their own Inbox rows.
    /// Outgoing <c>ack</c>/<c>rej</c> TX never show green (no ack-of-ack); yellow Digipeated only.
    /// </summary>
    public static (string Mark, string? Tip, string Kind, IBrush? Brush) ResolveSentMark(AprsMessage message)
    {
        if (!message.IsOutgoing)
            return ("", null, "", null);

        var isOutgoingAck = AprsCodec.IsAckOrRejectBody(message.Body);
        if (!isOutgoingAck && message.Acknowledged)
            return ("✓", "Acknowledged", "acknowledged", AckGreen);
        if (message.Digipeated)
            return ("✓", "Digipeated", "digipeated", DigipeatedYellow);
        return ("", null, "", null);
    }

    public static TrafficListItemViewModel FromBeacon(AprsBeacon beacon) => new()
    {
        TimestampUtc = beacon.TimestampUtc,
        TimeDisplay = beacon.TimestampDisplay,
        From = beacon.Callsign,
        To = beacon.Destination?.Trim() ?? "",
        Direction = beacon.IsOutgoing ? "TX" : "RX",
        Body = NormalizeListBody(
            string.IsNullOrWhiteSpace(beacon.Comment) ? (beacon.Location ?? "") : beacon.Comment!),
        AckMark = "",
        AckToolTip = null,
        AckMarkKind = "",
        AckMarkForeground = null,
        Direct = !beacon.IsOutgoing && beacon.HeardDirect ? "Y" : "",
        Igated = beacon.WasIgated ? "Y" : "",
        Payload = beacon
    };

    /// <summary>Collapse CR/LF/controls so traffic list rows stay one line tall (e.g. ack95).</summary>
    public static string NormalizeListBody(string? body) =>
        AprsCodec.SanitizeMessageText(body);
}
