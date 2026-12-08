using CozmoAPRS.Models;
using CozmoAPRS.Protocol;

namespace CozmoAPRS.ViewModels;

/// <summary>One row in the conversation / beacon list above the detail pane.</summary>
public sealed class TrafficListItemViewModel
{
    public required DateTimeOffset TimestampUtc { get; init; }
    public string TimeDisplay { get; init; } = string.Empty;
    public string From { get; init; } = string.Empty;
    public string To { get; init; } = string.Empty;
    public string Direction { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public string AckMark { get; init; } = string.Empty;
    public string? AckToolTip { get; init; }
    public string Direct { get; init; } = string.Empty;
    public string Igated { get; init; } = string.Empty;
    public required object Payload { get; init; }

    /// <summary>True for Outbox/Sent rows — enables Re-send context menu.</summary>
    public bool IsOutgoingMessage => Payload is AprsMessage { IsOutgoing: true };

    public static TrafficListItemViewModel FromMessage(AprsMessage message) => new()
    {
        TimestampUtc = message.TimestampUtc,
        TimeDisplay = message.TimestampDisplay,
        From = message.FromCallsign,
        To = message.ToCallsign.Trim(),
        Direction = message.IsOutgoing ? "TX" : "RX",
        // Single-line list: strip CR/LF left in older stored ack/message bodies.
        Body = NormalizeListBody(message.Body),
        AckMark = message.IsOutgoing && message.Acknowledged ? "✓" : "",
        AckToolTip = message.IsOutgoing && message.Acknowledged ? "Acknowledged" : null,
        Direct = !message.IsOutgoing && message.HeardDirect ? "Y" : "",
        Igated = message.WasIgated ? "Y" : "",
        Payload = message
    };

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
        Direct = !beacon.IsOutgoing && beacon.HeardDirect ? "Y" : "",
        Igated = beacon.WasIgated ? "Y" : "",
        Payload = beacon
    };

    /// <summary>Collapse CR/LF/controls so traffic list rows stay one line tall (e.g. ack95).</summary>
    public static string NormalizeListBody(string? body) =>
        AprsCodec.SanitizeMessageText(body);
}
