namespace CozmoAPRS.Protocol;

/// <summary>
/// Rules for attaching inbound APRS <c>ack</c>/<c>rej</c> packets to local Sent rows.
/// Message IDs are only two digits (00–99) and wrap, so callsign+id alone is not enough.
/// </summary>
public static class AckCorrelation
{
    /// <summary>
    /// An inbound ack/rej may only mark a Sent row when
    /// <c>sentAt &lt;= ackHeardAt &lt;= sentAt + Window</c>.
    /// 24 hours is far above normal digipeater / ISS round-trip delay and far below
    /// typical reuse of the same 00–99 id to the same peer, so a week-later ack cannot
    /// checkmark an earlier wrap of that id.
    /// </summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(24);

    /// <summary>
    /// True when the ack/rej hear time is at/after the send and within <see cref="Window"/>
    /// (or <paramref name="window"/> when provided).
    /// </summary>
    public static bool FitsWindow(
        DateTimeOffset sentAt,
        DateTimeOffset ackHeardAt,
        TimeSpan? window = null)
    {
        var maxAge = window ?? Window;
        if (ackHeardAt < sentAt)
            return false;
        return ackHeardAt - sentAt <= maxAge;
    }
}
