namespace CozmoAPRS.Protocol;

/// <summary>
/// Maps AX.25 APRS destination (tocall / app ID) codes to friendly application names
/// using the aprs-deviceid <c>tocalls.yaml</c> catalog (https://github.com/aprsorg/aprs-deviceid).
/// </summary>
public static class AprsTocallLookup
{
    private static readonly object Gate = new();
    private static AprsDeviceIdCatalog _catalog = AprsDeviceIdCatalog.Empty;

    /// <summary>Replace the in-memory deviceid catalog (loaded from cache/network/seed).</summary>
    public static void ReplaceCatalog(AprsDeviceIdCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        lock (Gate)
            _catalog = catalog;
    }

    public static AprsDeviceIdCatalog CurrentCatalog
    {
        get { lock (Gate) return _catalog; }
    }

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

        // Exact aprs-deviceid entry wins (so APCZMO resolves from cache when published).
        // Our allocated tocall then uses the identity fallback — do not let broad wildcards
        // like APC??? claim it before the YAML has an exact APCZMO row.
        lock (Gate)
        {
            if (_catalog.TryResolveExact(code, out var exactName))
                return string.IsNullOrWhiteSpace(exactName) ? code : $"{code} ({exactName})";
        }

        if (string.Equals(code, AprsIdentity.TxDestinationTocall, StringComparison.Ordinal))
            return $"{code} ({AprsIdentity.TxDestinationDisplayName})";

        lock (Gate)
        {
            if (_catalog.TryResolve(code, out var name))
                return string.IsNullOrWhiteSpace(name) ? code : $"{code} ({name})";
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
