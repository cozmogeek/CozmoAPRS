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

    /// <summary>
    /// True when RF heard a digipeated copy of this local TX (same peer/id within the
    /// correlation window). UI shows a yellow ✓ until <see cref="Acknowledged"/> (green).
    /// </summary>
    public bool Digipeated { get; set; }

    /// <summary>True after this RF-heard packet was successfully forwarded to APRS-IS (RF→iGate).</summary>
    public bool WasIgated { get; set; }

    /// <summary>
    /// True when this packet was heard over RF with an empty digipeater path (direct, non-repeated).
    /// Outgoing local TX is not "heard"; RF echoes set this from the received frame path.
    /// </summary>
    public bool HeardDirect { get; init; }

    /// <summary>Digipeater path as heard (empty for direct).</summary>
    public string? DigipeaterPath { get; init; }

    /// <summary>AX.25 destination address (APRS tocall / application ID), e.g. APK003.</summary>
    public string? Destination { get; init; }

    /// <summary>Full TNC-2 monitor line when known (SOURCE&gt;DEST[,VIA]:info).</summary>
    public string? RawPacket { get; init; }

    public string TimestampDisplay => UtcTimestamp.Format(TimestampUtc);

    /// <summary>Thread key for overheard traffic between two stations (alphabetical).</summary>
    public static string ThreadKey(string a, string b)
    {
        var x = a.Trim().ToUpperInvariant();
        var y = b.Trim().ToUpperInvariant();
        return string.CompareOrdinal(x, y) <= 0 ? $"{x} & {y}" : $"{y} & {x}";
    }
}
