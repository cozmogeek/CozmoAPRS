namespace CozmoAPRS.Protocol;

/// <summary>
/// Maps AX.25 APRS destination (tocall) codes to friendly application names.
/// Based on WB4APR tocalls.txt / common community tables (aprs.org, aprs.fi device IDs).
/// </summary>
public static class AprsTocallLookup
{
    /// <summary>Exact tocall → name (no SSID).</summary>
    private static readonly Dictionary<string, string> Exact = new(StringComparer.OrdinalIgnoreCase)
    {
        ["APRS"] = "Generic APRS",
        ["APK003"] = "Kenwood TH-D72",
        ["APK004"] = "Kenwood TH-D74",
        ["APK102"] = "Kenwood TM-D710",
        ["APAND1"] = "APRSdroid (pre-release)",
        ["APBT62"] = "BTech DMR 6x2",
        ["APAT51"] = "Anytone AT-D578UV",
        ["APY008"] = "Yaesu VX-8",
        ["APY01D"] = "Yaesu FT1D",
        ["APY02D"] = "Yaesu FT2D",
        ["APY03D"] = "Yaesu FT3D",
        ["APY05D"] = "Yaesu FT5D",
        ["APY100"] = "Yaesu FTM-100D",
        ["APY300"] = "Yaesu FTM-300D",
        ["APY350"] = "Yaesu FTM-350",
        ["APY400"] = "Yaesu FTM-400D",
        ["API31"] = "Icom ID-31",
        ["API51"] = "Icom ID-51",
        ["API410"] = "Icom ID-4100",
        ["API510"] = "Icom ID-5100",
        ["API710"] = "Icom IC-7100",
        ["API880"] = "Icom ID-880",
        ["API910"] = "Icom IC-9100",
        ["API970"] = "Icom IC-9700",
        ["APDPRS"] = "D-STAR APRS",
        ["APRHH2"] = "HamHud 2",
        ["APCSMS"] = "Cosmos SMS gateway",
        ["APOT2"] = "OpenTracker 2",
        ["BEACON"] = "Beacon",
        ["CQ"] = "CQ",
        ["QST"] = "QST",
        ["ALL"] = "All stations",
    };

    /// <summary>
    /// Prefix → name, longest first. Trailing digits/letters after the prefix are version nibble.
    /// </summary>
    private static readonly (string Prefix, string Name)[] Prefixes =
    [
        ("APDR", "APRSdroid"),
        ("APDW", "Dire Wolf"),
        ("APWW", "APRSISCE/32"),
        ("APWA", "APRSISCE (Android)"),
        ("APWM", "APRSISCE"),
        ("APFI", "aprs.fi"),
        ("APSC", "aprsc"),
        ("APU2", "UI-View32"),
        ("APU1", "UI-View16"),
        ("APU3", "UI-View terminal"),
        ("APX", "Xastir"),
        ("APW", "WinAPRS"),
        ("APM", "MacAPRS"),
        ("APS", "APRS+SA"),
        ("APR8", "APRSdos"),
        ("APK0", "Kenwood TH-D7"),
        ("APK1", "Kenwood TM-D700/D710"),
        ("APY", "Yaesu radio"),
        ("API", "Icom D-STAR/APRS"),
        ("APAT8", "Anytone HT"),
        ("APAT", "Anytone"),
        ("APN3", "Kantronics KPC-3"),
        ("APN9", "Kantronics KPC-9612"),
        ("APNU", "UIdigi"),
        ("APND", "DIGI_NED"),
        ("APNK", "Kantronics KAM"),
        ("APNW", "Microsat / WX digi"),
        ("APNV", "VP digi"),
        ("APBPQ", "G8BPQ digipeater/IGate"),
        ("APBM", "BrandMeister DMR"),
        ("APDG", "ircDDB D-STAR gateway"),
        ("APDN", "APRSduino"),
        ("APDO", "D-STAR node"),
        ("APDV", "SSTV with APRS"),
        ("APDU", "U2APRS"),
        ("APDT", "APRStouch Tone"),
        ("APDS", "dsDigi / dsTracker"),
        ("APDI", "DIXPRS / digi-on"),
        ("APJA", "JavAPRS"),
        ("APJE", "JeAPRS"),
        ("APJI", "jAPRSIgate"),
        ("APJS", "javAPRSSrvr"),
        ("APJY", "YAAC"),
        ("APJ8", "JS8Call"),
        ("APIN", "PinPoint APRS"),
        ("APIE", "PiAPRS"),
        ("APIC", "Pic IGate"),
        ("APGO", "APRS-Go"),
        ("APOA", "OpenAPRS"),
        ("APOT", "OpenTracker"),
        ("APOSB", "openSPOT3"),
        ("APOSW", "openSPOT2"),
        ("APOZ", "KissOZ tracker"),
        ("APPT", "KetaiTracker"),
        ("APPI", "PicoAPRS"),
        ("APPM", "RTL-SDR IGate"),
        ("APQTH", "QTH.app"),
        ("APRG", "aprsg"),
        ("APRD", "APRSdata / APRSdr"),
        ("APRA", "Radiosonde tracking"),
        ("APSM", "SMSGTE"),
        ("APSK", "APRS Messenger"),
        ("APST", "Balloon / sat ops tracker"),
        ("APSA", "SARTrack"),
        ("APSF", "F5OPV embedded"),
        ("APT2", "TinyTrak II"),
        ("APT3", "TinyTrak III"),
        ("APTT", "TinyTrak"),
        ("APTB", "TinyAPRS"),
        ("APTW", "Byonics WXTrak"),
        ("APTV", "ATV / APRN / SSTV"),
        ("APTP", "TARPN tracker"),
        ("APTA", "tiny track"),
        ("APLG", "LoRa gateway/digi"),
        ("APLT", "LoRa tracker"),
        ("APLO", "LoRa KISS TNC/tracker"),
        ("APLI", "LightAPRS"),
        ("APLC", "APRScube"),
        ("APLS", "SARIMESH"),
        ("APMI", "Microsat"),
        ("APMG", "PiCrumbs / MiniGate"),
        ("APMQ", "Ham Radio of Things"),
        ("APMT", "LZ1PPL tracker"),
        ("APMP", "WXBot"),
        ("APHB", "DMR Gateway"),
        ("APHT", "HMTracker"),
        ("APHW", "HamWAN"),
        ("APHA", "SM2APRS"),
        ("APHK", "LA1BR tracker/digi"),
        ("APAGW", "AGWtracker"),
        ("APAG", "AGATE"),
        ("APAW", "AGWPE"),
        ("APAL", "Alinco digi"),
        ("APAM", "Altus Metrum"),
        ("APAV", "SainSonic AP510"),
        ("APAF", "AFilter"),
        ("APAX", "AFilterX"),
        ("APAH", "AHub"),
        ("APBL", "BigRedBee BeeLine"),
        ("APBK", "Bravo Tracker"),
        ("APB2", "MF2APRS balloon"),
        ("APBS", "HamBSD"),
        ("APFG", "Flood Gage"),
        ("APFP", "FreeDV"),
        ("APGB", "GoBalloon"),
        ("APGD", "Graphic Data Terminal"),
        ("APVR", "IRLP"),
        ("APVE", "EchoLink"),
        ("APVL", "I-LINK"),
        ("APVM", "DRCC-DVM"),
        ("APZ", "Experimental"),
        ("APN", "Network digipeater / TNC"),
        ("APC", "Cellular APRS"),
        ("APD", "Digital voice / DF / gateway"),
        ("APE", "Telemetry / ESP / email gateway"),
        ("APF", "Firenet / aprs.fi family"),
        ("APG", "Gateway / balloon"),
        ("APH", "Tracker / HamWAN"),
        ("APJ", "Java APRS family"),
        ("APK", "Kenwood"),
        ("APL", "LoRa / LightAPRS / cube"),
        ("APP", "APRS library / Pico / Ketai"),
        ("APQ", "QTH / earthquake"),
        ("APR", "APRSdos / radiosonde / igate"),
        ("APT", "TinyTrak family"),
        ("APU", "UI-View"),
        ("APV", "Voice over IP linking"),
        ("AP1", "TAPR / specialized tracker"),
    ];

    /// <summary>
    /// Resolve a destination/tocall into display text: <c>APK003 (Kenwood TH-D72)</c>
    /// or the raw code when unknown.
    /// </summary>
    public static string Format(string? tocall)
    {
        if (string.IsNullOrWhiteSpace(tocall))
            return string.Empty;

        var code = StripSsid(tocall.Trim().ToUpperInvariant());
        if (code.Length == 0)
            return string.Empty;

        if (Exact.TryGetValue(code, out var exact))
            return $"{code} ({exact})";

        foreach (var (prefix, name) in Prefixes)
        {
            if (code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                code.Length >= prefix.Length)
                return $"{code} ({name})";
        }

        if (code.StartsWith("AP", StringComparison.OrdinalIgnoreCase))
            return $"{code} (APRS application)";

        return code;
    }

    public static string StripSsid(string callsign)
    {
        var dash = callsign.IndexOf('-');
        return dash < 0 ? callsign : callsign[..dash];
    }
}
