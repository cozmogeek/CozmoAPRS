using CozmoAPRS.Models.Settings;

namespace CozmoAPRS.Protocol;

/// <summary>Decide whether an RF-heard packet may be RF→iGated under the configured submit mode.</summary>
public static class IgateSubmitPolicy
{
    public static string DefaultAllowedDigipeaters => IgateSubmitPolicyDefaults.AllowedDigipeaters;

    /// <summary>
    /// RF→iGate eligibility from the TNC-2 line (preferred). Parses source + digi path so
    /// ISS/satellite beacons match when the allow-list call appears as source (e.g. RS0ISS&gt;…,SGATE)
    /// or as a used/unused digi (e.g. …,RS0ISS*:), for both messages and position/beacons.
    /// </summary>
    public static bool AllowsPacket(
        IgateSubmitMode mode,
        string? tnc2Packet,
        string? allowedDigipeatersCsv,
        bool heardDirectFallback = false,
        string? digipeaterPathFallback = null,
        string? sourceCallsignFallback = null)
    {
        if (TryParseTnc2Addresses(tnc2Packet, out var source, out var digiPath))
        {
            var direct = string.IsNullOrWhiteSpace(digiPath);
            return Allows(mode, direct, digiPath, allowedDigipeatersCsv, source);
        }

        return Allows(
            mode,
            heardDirectFallback,
            digipeaterPathFallback,
            allowedDigipeatersCsv,
            sourceCallsignFallback);
    }

    public static bool Allows(
        IgateSubmitMode mode,
        bool heardDirect,
        string? digipeaterPath,
        string? allowedDigipeatersCsv,
        string? sourceCallsign = null)
    {
        return mode switch
        {
            IgateSubmitMode.DirectOnly => heardDirect,
            IgateSubmitMode.All => true,
            IgateSubmitMode.DirectOrListedDigis =>
                heardDirect
                || PathContainsAllowedDigi(digipeaterPath, allowedDigipeatersCsv)
                || SourceIsAllowed(sourceCallsign, allowedDigipeatersCsv),
            _ => heardDirect
        };
    }

    /// <summary>
    /// True when an allow-list callsign appears in the digi via list (with or without trailing '*').
    /// Used for RF→iGate eligibility; tree coloring uses <see cref="PathContainsUsedAllowedDigi"/>.
    /// </summary>
    public static bool PathContainsAllowedDigi(string? digipeaterPath, string? allowedDigipeatersCsv)
    {
        var allowed = ParseCallsignList(allowedDigipeatersCsv);
        if (allowed.Count == 0)
            return false;

        foreach (var token in ParsePathTokens(digipeaterPath))
        {
            foreach (var allow in allowed)
            {
                if (CallsignsMatch(token, allow))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when any digipeater via has the used-flag <c>*</c> (packet was repeated).
    /// Unused vias only (e.g. <c>SGATE,WIDE2-1</c>) do not count.
    /// </summary>
    public static bool PathHasUsedDigi(string? digipeaterPath)
    {
        if (string.IsNullOrWhiteSpace(digipeaterPath))
            return false;

        foreach (var part in digipeaterPath.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.EndsWith('*'))
                return true;
        }

        return false;
    }

    /// <summary>
    /// True when an allow-list callsign appears as a <em>used</em> digi (trailing <c>*</c>).
    /// Source callsign on the allow list does not count — that is not digipeating.
    /// </summary>
    public static bool PathContainsUsedAllowedDigi(string? digipeaterPath, string? allowedDigipeatersCsv)
    {
        var allowed = ParseCallsignList(allowedDigipeatersCsv);
        if (allowed.Count == 0 || string.IsNullOrWhiteSpace(digipeaterPath))
            return false;

        foreach (var part in digipeaterPath.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!part.EndsWith('*'))
                continue;

            var call = NormalizeCallToken(part);
            if (call.Length == 0)
                continue;

            foreach (var allow in allowed)
            {
                if (CallsignsMatch(call, allow))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when the AX.25 source matches the allow list (ISS/DP0SNX/BJ1SI beacons whose
    /// digi path is ARISS/SGATE/etc., not their own call).
    /// </summary>
    public static bool SourceIsAllowed(string? sourceCallsign, string? allowedDigipeatersCsv)
    {
        if (string.IsNullOrWhiteSpace(sourceCallsign))
            return false;

        var source = NormalizeCallToken(sourceCallsign);
        if (source.Length == 0)
            return false;

        foreach (var allow in ParseCallsignList(allowedDigipeatersCsv))
        {
            if (CallsignsMatch(source, allow))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Exact CALL-SSID match, or base-call match when the allow-list entry has no SSID
    /// (so <c>RS0ISS</c> matches <c>RS0ISS-4</c>).
    /// </summary>
    public static bool CallsignsMatch(string pathToken, string allowedCall)
    {
        if (string.Equals(pathToken, allowedCall, StringComparison.OrdinalIgnoreCase))
            return true;

        // Allow-list without SSID → any SSID of that digi/source.
        if (!allowedCall.Contains('-', StringComparison.Ordinal))
        {
            var pathBase = BaseCall(pathToken);
            return string.Equals(pathBase, allowedCall, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    public static string BaseCall(string callOrCallSsid)
    {
        var dash = callOrCallSsid.IndexOf('-');
        return dash < 0 ? callOrCallSsid : callOrCallSsid[..dash];
    }

    public static HashSet<string> ParseCallsignList(string? csv)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(csv))
            return set;

        foreach (var part in csv.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var call = NormalizeCallToken(part);
            if (call.Length > 0)
                set.Add(call);
        }

        return set;
    }

    public static IEnumerable<string> ParsePathTokens(string? digipeaterPath)
    {
        if (string.IsNullOrWhiteSpace(digipeaterPath))
            yield break;

        foreach (var part in digipeaterPath.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var call = NormalizeCallToken(part);
            if (call.Length > 0)
                yield return call;
        }
    }

    /// <summary>
    /// Build the APRS-IS RF→iGate wire line: append <c>,qAR,IGATECALL</c> (IGate Details).
    /// Note: aprsc still replaces the path with <c>TCPIP*,qAC</c> when FROMCALL equals the
    /// verified login — use a login SSID different from RF FROMCALL to keep digipeat + qAR.
    /// Returns null when the packet must not be gated (TCPIP/TCPXX/RFONLY/NOGATE, or bad header).
    /// </summary>
    public static string? FormatRfIgateSubmitLine(string? tnc2Packet, string? igateCallsign)
    {
        if (string.IsNullOrWhiteSpace(tnc2Packet) || string.IsNullOrWhiteSpace(igateCallsign))
            return null;

        var line = tnc2Packet.TrimEnd('\r', '\n');
        var gt = line.IndexOf('>');
        var colon = gt > 0 ? line.IndexOf(':', gt + 1) : -1;
        if (gt <= 0 || colon < 0)
            return null;

        var header = line[..colon];
        var info = line[colon..]; // includes ':'

        // Never re-gate internet / RFONLY / NOGATE traffic.
        if (header.Contains("TCPIP", StringComparison.OrdinalIgnoreCase) ||
            header.Contains("TCPXX", StringComparison.OrdinalIgnoreCase) ||
            header.Contains("RFONLY", StringComparison.OrdinalIgnoreCase) ||
            header.Contains("NOGATE", StringComparison.OrdinalIgnoreCase))
            return null;

        // Already has a q-construct — leave as-is (should not appear on RF, but be safe).
        if (header.Contains(",qA", StringComparison.OrdinalIgnoreCase))
            return line;

        var igate = NormalizeCallToken(igateCallsign);
        if (igate.Length == 0)
            return null;

        // Bidirectional RF client → qAR (not receive-only qAO).
        return $"{header},qAR,{igate}{info}";
    }

    /// <summary>
    /// Split a TNC-2 monitor line into source and digipeater via list.
    /// Format: <c>SOURCE&gt;DEST[,VIA…]:info</c> (Mic-E/compressed info may contain binary-ish chars).
    /// </summary>
    public static bool TryParseTnc2Addresses(string? tnc2, out string source, out string digipeaterPath)
    {
        source = string.Empty;
        digipeaterPath = string.Empty;
        if (string.IsNullOrWhiteSpace(tnc2))
            return false;

        var line = tnc2.TrimEnd('\r', '\n');
        var gt = line.IndexOf('>');
        if (gt <= 0)
            return false;

        var colon = line.IndexOf(':', gt + 1);
        if (colon < 0)
            return false;

        source = NormalizeCallToken(line[..gt]);
        if (source.Length == 0)
            return false;

        var destAndPath = line[(gt + 1)..colon];
        var comma = destAndPath.IndexOf(',');
        digipeaterPath = comma < 0 ? string.Empty : destAndPath[(comma + 1)..].Trim();
        return true;
    }

    /// <summary>Strip digipeat '*' and keep CALL or CALL-SSID uppercase.</summary>
    public static string NormalizeCallToken(string token)
    {
        token = token.Trim().TrimEnd('*').ToUpperInvariant();
        // Drop trailing used-flag junk; keep alnum and hyphen only.
        var chars = token.Where(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-').ToArray();
        return new string(chars);
    }
}
