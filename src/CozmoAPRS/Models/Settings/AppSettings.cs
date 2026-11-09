namespace CozmoAPRS.Models.Settings;

public sealed class AppSettings
{
    public AprsSettings Aprs { get; set; } = new();
    public TncSettings Tnc { get; set; } = new();
    public AprsIsSettings AprsIs { get; set; } = new();
    public List<string> RecentCallsigns { get; set; } = [];

    /// <summary>Width in pixels of the main-window traffic tree pane.</summary>
    public double TreePaneWidth { get; set; } = 280;

    /// <summary>Height in pixels of the main-window message history pane.</summary>
    public double HistoryPaneHeight { get; set; } = 180;

    /// <summary>Height in pixels of the callsign traffic-list pane above message details.</summary>
    public double TrafficListPaneHeight { get; set; } = 220;

    /// <summary>
    /// When true, the traffic tree hides digipeated-only RX (keeps HeardDirect and local TX/outbox).
    /// </summary>
    public bool OnlyShowDirectPackets { get; set; }
}
