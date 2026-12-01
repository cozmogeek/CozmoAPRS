using System.Text.RegularExpressions;

namespace CozmoAPRS.Protocol;

/// <summary>
/// Extract an APRS callsign token from a message-history line at a character index
/// (for double-click → aprs.fi).
/// </summary>
public static partial class HistoryCallsign
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "RX", "TX", "BEACON", "UTC", "APRS", "IS",
        "LOGIN", "REJECTED", "UNVERIFIED", "VERIFIED", "LOGRESP",
        "SERVER", "FAILED", "FAIL", "WRITE", "CONNECT", "CONNECTED",
        "DISCONNECTED", "SKIPPED", "REQUIRED", "ERROR", "CLOSED",
        "CONNECTION", "PASSCODE", "IGATE", "CALLSIGN", "BEFORE",
        "CONNECTING", "INVALID", "DENIED", "RESPONSE", "READ"
    };

    /// <summary>Build the aprs.fi raw-packets URL for a callsign (with optional SSID).</summary>
    public static string BuildAprsFiRawUrl(string callsign) =>
        $"https://aprs.fi/?c=raw&call={Uri.EscapeDataString(NormalizeForUrl(callsign))}";

    /// <summary>Build the aprs.fi map URL focused on a callsign (GPS / station view).</summary>
    public static string BuildAprsFiMapUrl(string callsign) =>
        $"https://aprs.fi/#!call={Uri.EscapeDataString(NormalizeForUrl(callsign))}";

    public static string NormalizeForUrl(string callsign)
    {
        callsign = callsign.Trim().TrimEnd('*').ToUpperInvariant();
        return callsign;
    }

    /// <summary>
    /// If <paramref name="charIndex"/> falls on (or immediately after) a callsign-like token
    /// in <paramref name="line"/>, return that callsign (CALL or CALL-SSID, no digipeat '*').
    /// </summary>
    public static bool TryGetAt(string? line, int charIndex, out string callsign)
    {
        callsign = string.Empty;
        if (string.IsNullOrEmpty(line))
            return false;

        if (charIndex < 0)
            charIndex = 0;
        if (charIndex >= line.Length)
            charIndex = line.Length - 1;

        // If the click landed on a separator, prefer the token to the left.
        if (!IsTokenChar(line[charIndex]) && charIndex > 0 && IsTokenChar(line[charIndex - 1]))
            charIndex--;

        if (!IsTokenChar(line[charIndex]))
            return false;

        var start = charIndex;
        while (start > 0 && IsTokenChar(line[start - 1]))
            start--;

        var end = charIndex;
        while (end + 1 < line.Length && IsTokenChar(line[end + 1]))
            end++;

        var token = line[start..(end + 1)];
        if (!TryNormalizeToken(token, out callsign))
            return false;

        return true;
    }

    public static bool TryNormalizeToken(string token, out string callsign)
    {
        callsign = string.Empty;
        if (string.IsNullOrWhiteSpace(token))
            return false;

        token = token.Trim().TrimEnd('*').ToUpperInvariant();
        if (!CallsignPattern().IsMatch(token))
            return false;

        var dash = token.IndexOf('-');
        var bas = dash < 0 ? token : token[..dash];
        if (bas.Length is < 1 or > 6)
            return false;
        if (!bas.Any(char.IsLetter))
            return false;
        if (Reserved.Contains(bas) || Reserved.Contains(token))
            return false;

        if (dash >= 0)
        {
            if (!int.TryParse(token[(dash + 1)..], out var ssid) || ssid is < 0 or > 15)
                return false;
        }

        callsign = token;
        return true;
    }

    private static bool IsTokenChar(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '*';

    [GeneratedRegex(@"^[A-Z0-9]{1,6}(-\d{1,2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex CallsignPattern();
}
