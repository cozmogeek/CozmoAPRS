namespace CozmoAPRS.Models;

public sealed class AprsBeacon
{
    public required string Callsign { get; init; }
    public string? Comment { get; init; }
    public string? Location { get; init; }
    public string? Path { get; init; }
    public DateTimeOffset TimestampUtc { get; init; } = UtcTimestamp.Now;
    public bool IsOutgoing { get; init; }

    /// <summary>True after this RF-heard beacon was successfully forwarded to APRS-IS (RF→iGate).</summary>
    public bool WasIgated { get; set; }

    /// <summary>True when heard over RF with an empty digipeater path (direct, non-repeated).</summary>
    public bool HeardDirect { get; init; }

    public string TimestampDisplay => UtcTimestamp.Format(TimestampUtc);

    public string Summary =>
        string.IsNullOrWhiteSpace(Comment)
            ? $"{Callsign} @ {TimestampDisplay}"
            : $"{Callsign}: {Comment} @ {TimestampDisplay}";
}
