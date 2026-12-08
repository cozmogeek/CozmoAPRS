using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace CozmoAPRS.Models.Settings;

public sealed class AprsIsSettings
{
    /// <summary>
    /// When enabled, packets heard over RF (TNC) may be forwarded to APRS-IS per
    /// <see cref="IgateSubmitMode"/>. Local TX is never sent directly to APRS-IS;
    /// messaging UI never displays APRS-IS-sourced traffic.
    /// </summary>
    public bool EnableRfToIgate { get; set; } = false;

    /// <summary>
    /// Optional APRS-IS login / qAR callsign-SSID. When blank, uses the RF callsign
    /// from APRS Config. Use a different SSID than RF TX (e.g. KM7DOS-10 while RF is
    /// KM7DOS) so servers keep digipeat path + qAR on own-station RF echoes — aprsc
    /// forces TCPIP*,qAC whenever FROMCALL equals the verified login.
    /// </summary>
    public string LoginCallsign { get; set; } = string.Empty;

    /// <summary>
    /// Callsign used for APRS-IS <c>user</c> login and <c>,qAR,IGATECALL</c>.
    /// Prefers <see cref="LoginCallsign"/> when set; otherwise <paramref name="rfCallsign"/>.
    /// </summary>
    public string ResolveLoginCallsign(string? rfCallsign)
    {
        var login = LoginCallsign?.Trim() ?? string.Empty;
        if (login.Length > 0)
            return login.ToUpperInvariant();
        return (rfCallsign ?? string.Empty).Trim().ToUpperInvariant();
    }

    /// <summary>Which RF-heard packets are eligible for RF→iGate (when EnableRfToIgate is on).</summary>
    public IgateSubmitMode IgateSubmitMode { get; set; } = IgateSubmitMode.DirectOrListedDigis;

    /// <summary>
    /// Comma-separated callsigns for <see cref="IgateSubmitMode.DirectOrListedDigis"/>
    /// (default RS0ISS,DP0SNX,BJ1SI). Matched against digi via (used or unused; '*' ignored)
    /// and against the AX.25 source so ISS/satellite beacons are eligible too.
    /// </summary>
    public string AllowedIgateDigipeaters { get; set; } = IgateSubmitPolicyDefaults.AllowedDigipeaters;

    public string Passcode { get; set; } = string.Empty;
    public string SelectedServer { get; set; } = "noam.aprs2.net";
    public int ServerPort { get; set; } = 14580;
    public bool ConnectAutomatically { get; set; } = true;

    /// <summary>Seconds to wait before auto-reconnect after a drop or failed connect (default 5).</summary>
    public int ReconnectDelaySeconds { get; set; } = 5;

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

    [JsonIgnore]
    public bool CanSendToAprsIs => !string.IsNullOrWhiteSpace(Passcode);
}
