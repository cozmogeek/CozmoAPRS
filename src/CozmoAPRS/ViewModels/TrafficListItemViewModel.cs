using CozmoAPRS.Models;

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
        Body = message.Body,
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
        Body = string.IsNullOrWhiteSpace(beacon.Comment) ? (beacon.Location ?? "") : beacon.Comment!,
        Direct = !beacon.IsOutgoing && beacon.HeardDirect ? "Y" : "",
        Igated = beacon.WasIgated ? "Y" : "",
        Payload = beacon
    };
}
