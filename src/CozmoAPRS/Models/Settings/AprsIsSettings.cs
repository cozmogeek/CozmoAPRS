using System.Collections.ObjectModel;

namespace CozmoAPRS.Models.Settings;

public sealed class AprsIsSettings
{
    /// <summary>
    /// When enabled, packets heard over RF (TNC) are forwarded to APRS-IS — including other
    /// stations and digipeated/satellite echoes of our own traffic. Local TX is never sent
    /// directly to APRS-IS; messaging UI never displays APRS-IS-sourced traffic.
    /// </summary>
    public bool EnableRfToIgate { get; set; } = true;

    public string Passcode { get; set; } = string.Empty;
    public string SelectedServer { get; set; } = "noam.aprs2.net";
    public int ServerPort { get; set; } = 14580;
    public bool ConnectAutomatically { get; set; } = true;

    /// <summary>
    /// When enabled, APRS-IS connect/disconnect, # logresp, and each RF→iGate submit
    /// are appended to message history (errors always appear regardless).
    /// </summary>
    public bool LogDebugToHistory { get; set; }

    public ObservableCollection<string> Servers { get; set; } = new(DefaultServers);

    public static IReadOnlyList<string> DefaultServers { get; } =
    [
        "noam.aprs2.net",
        "soam.aprs2.net",
        "euro.aprs2.net",
        "asia.aprs2.net",
        "aunz.aprs2.net",
        "rotate.aprs2.net"
    ];

    public bool CanSendToAprsIs => !string.IsNullOrWhiteSpace(Passcode);
}
