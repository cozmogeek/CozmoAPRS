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
    /// APRS-IS login / qAR callsign-SSID. Defaults to RF base callsign + <c>-10</c>
    /// (e.g. KM7DOS → KM7DOS-10). Choose a different SSID than RF TX if you want to
    /// iGate your own heard/repeated messages from RF.
    /// </summary>
    public string LoginCallsign { get; set; } = string.Empty;

    /// <summary>Default iGate login SSID appended to the RF base callsign.</summary>
    public const int DefaultLoginSsid = 10;

    /// <summary>
    /// Callsign used for APRS-IS <c>user</c> login and <c>,qAR,IGATECALL</c>.
    /// Prefers <see cref="LoginCallsign"/> when set; otherwise builds RF base + <c>-10</c>,
    /// then falls back to <paramref name="rfCallsign"/>.
    /// </summary>
    public string ResolveLoginCallsign(string? rfCallsign)
    {
        var login = LoginCallsign?.Trim() ?? string.Empty;
        if (login.Length > 0)
            return login.ToUpperInvariant();

        var auto = BuildDefaultLoginCallsign(rfCallsign);
        if (auto.Length > 0)
            return auto;

        return (rfCallsign ?? string.Empty).Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Base callsign without SSID (e.g. <c>KM7DOS-7</c> → <c>KM7DOS</c>).
    /// </summary>
    public static string BaseCallsign(string? callsign)
    {
        var trimmed = (callsign ?? string.Empty).Trim().ToUpperInvariant();
        if (trimmed.Length == 0)
            return string.Empty;
        var dash = trimmed.IndexOf('-');
        return dash > 0 ? trimmed[..dash] : trimmed;
    }

    /// <summary>
    /// Auto default for the IS login field: usable RF base + <c>-10</c> (e.g. <c>KM7DOS-10</c>).
    /// Empty when RF callsign is blank/N0CALL.
    /// </summary>
    public static string BuildDefaultLoginCallsign(string? rfCallsign)
    {
        var baseCall = BaseCallsign(rfCallsign);
        if (!AprsSettings.IsUsableStationCallsign(baseCall))
            return string.Empty;
        return $"{baseCall}-{DefaultLoginSsid}";
    }

    /// <summary>
    /// True when <paramref name="loginCallsign"/> equals the auto default for
    /// <paramref name="rfCallsign"/> (case-insensitive).
    /// </summary>
    public static bool IsAutoDefaultLoginCallsign(string? loginCallsign, string? rfCallsign)
    {
        var auto = BuildDefaultLoginCallsign(rfCallsign);
        if (auto.Length == 0)
            return false;
        return string.Equals(
            (loginCallsign ?? string.Empty).Trim(),
            auto,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Fill empty login with RF base-10, or retarget base-10 when RF callsign changed and
    /// login still matches the previous auto default. Never overwrites a custom override.
    /// Returns true when <see cref="LoginCallsign"/> changed.
    /// </summary>
    public bool SyncLoginCallsignWithRfCallsign(string? previousRfCallsign, string? newRfCallsign)
    {
        var nextAuto = BuildDefaultLoginCallsign(newRfCallsign);
        var current = LoginCallsign?.Trim() ?? string.Empty;

        if (current.Length == 0)
        {
            if (nextAuto.Length == 0)
                return false;
            LoginCallsign = nextAuto;
            return true;
        }

        if (nextAuto.Length == 0)
            return false;

        if (IsAutoDefaultLoginCallsign(current, previousRfCallsign) ||
            IsAutoDefaultLoginCallsign(current, newRfCallsign))
        {
            if (string.Equals(current, nextAuto, StringComparison.OrdinalIgnoreCase))
                return false;
            LoginCallsign = nextAuto;
            return true;
        }

        return false;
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
