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

    /// <summary>AX.25 destination address (APRS tocall / application ID), e.g. APK003.</summary>
    public string? Destination { get; init; }

    /// <summary>Full TNC-2 monitor line when known (SOURCE&gt;DEST[,VIA]:info).</summary>
    public string? RawPacket { get; init; }

    public string TimestampDisplay => UtcTimestamp.Format(TimestampUtc);

    /// <summary>
    /// True when free-text comment or location text contains <c>CQ</c> (listed under the CQ tree).
    /// </summary>
    public bool MentionsCq =>
        TextContainsCq(Comment) || TextContainsCq(Location);

    private static bool TextContainsCq(string? text) =>
        !string.IsNullOrWhiteSpace(text) &&
        text.Contains("CQ", StringComparison.OrdinalIgnoreCase);

    public string Summary
    {
        get
        {
            var loc = string.IsNullOrWhiteSpace(Location) ? null : Location.Trim();
            var comment = string.IsNullOrWhiteSpace(Comment) ? null : Comment.Trim();

            string? mid = null;
            if (loc is not null && comment is not null)
            {
                mid = comment.Contains(loc, StringComparison.OrdinalIgnoreCase)
                    ? comment
                    : $"{loc} {comment}";
            }
            else
                mid = loc ?? comment;

            return mid is null
                ? $"{Callsign} @ {TimestampDisplay}"
                : $"{Callsign}: {mid} @ {TimestampDisplay}";
        }
    }
}
