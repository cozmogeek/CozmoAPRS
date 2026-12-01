namespace CozmoAPRS.Models;

/// <summary>On-disk snapshot of messaging UI state (Direct Inbox / Messages / Beacons / Outbox / history).</summary>
public sealed class MessageStoreData
{
    public int SchemaVersion { get; set; } = 1;
    public int NextMessageId { get; set; } = 1;
    public List<AprsMessage> Messages { get; set; } = [];
    public List<AprsBeacon> Beacons { get; set; } = [];
    public List<HistoryLineEntry> HistoryLines { get; set; } = [];
}
