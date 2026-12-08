namespace CozmoAPRS.Models;

/// <summary>On-disk snapshot of messaging UI state (Inbox / CQ / Messages / Beacons / Outbox / history).</summary>
public sealed class MessageStoreData
{
    public int SchemaVersion { get; set; } = 1;
    public int NextMessageId { get; set; } = 1;

    /// <summary>
    /// One-time migration: Digipeated backfill from stored own digi echoes has already run.
    /// When false (legacy stores), load runs <c>BackfillDigipeatedFlags</c> once then sets this true.
    /// </summary>
    public bool DigipeatedBackfillCompleted { get; set; }

    public List<AprsMessage> Messages { get; set; } = [];
    public List<AprsBeacon> Beacons { get; set; } = [];
    public List<HistoryLineEntry> HistoryLines { get; set; } = [];
}
