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

    /// <summary>Main window width when not maximized.</summary>
    public double WindowWidth { get; set; } = 1100;

    /// <summary>Main window height when not maximized.</summary>
    public double WindowHeight { get; set; } = 700;

    /// <summary>Main window X pixel position when not maximized; null = OS default placement.</summary>
    public int? WindowX { get; set; }

    /// <summary>Main window Y pixel position when not maximized; null = OS default placement.</summary>
    public int? WindowY { get; set; }

    /// <summary>True when the main window should open maximized.</summary>
    public bool WindowMaximized { get; set; }

    /// <summary>
    /// When true, the traffic tree hides digipeated-only RX (keeps HeardDirect and local TX/outbox).
    /// </summary>
    public bool OnlyShowDirectPackets { get; set; }

    /// <summary>
    /// UTC time of the last successful aprs-deviceid <c>tocalls.yaml</c> download.
    /// Null until the first refresh; drives the 7-day + random-offset refresh schedule.
    /// </summary>
    public DateTimeOffset? AprsDeviceIdLastFetchUtc { get; set; }
}
