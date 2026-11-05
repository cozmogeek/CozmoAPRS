namespace CozmoAPRS.Models;

/// <summary>
/// An APRS message exchanged over RF only.
/// Design rules: no message RX via APRS-IS; no iGating messages over TCP/IP.
/// </summary>
public sealed class AprsMessage
{
    public required string FromCallsign { get; init; }
    public required string ToCallsign { get; init; }
    public required string Body { get; init; }
    public DateTimeOffset TimestampUtc { get; init; } = UtcTimestamp.Now;
    public bool IsOutgoing { get; init; }
    public string? MessageId { get; init; }
    public bool Acknowledged { get; set; }

    public string TimestampDisplay => UtcTimestamp.Format(TimestampUtc);

    /// <summary>Thread key for overheard traffic between two stations (alphabetical).</summary>
    public static string ThreadKey(string a, string b)
    {
        var x = a.Trim().ToUpperInvariant();
        var y = b.Trim().ToUpperInvariant();
        return string.CompareOrdinal(x, y) <= 0 ? $"{x} & {y}" : $"{y} & {x}";
    }
}
