using System.Text.RegularExpressions;

namespace CozmoAPRS.Protocol;

/// <summary>
/// Detect APRS-style GPS coordinates in UI text (double-click → aprs.fi map for associated callsign).
/// </summary>
public static partial class AprsCoordinate
{
    /// <summary>
    /// If <paramref name="charIndex"/> falls on an APRS uncompressed or decimal lat/lon token,
    /// returns that coordinate substring.
    /// </summary>
    public static bool TryGetAt(string? text, int charIndex, out string coordinate)
    {
        coordinate = string.Empty;
        if (string.IsNullOrEmpty(text))
            return false;

        if (charIndex < 0)
            charIndex = 0;
        if (charIndex >= text.Length)
            charIndex = text.Length - 1;

        foreach (Match m in UncompressedPattern().Matches(text))
        {
            if (charIndex >= m.Index && charIndex < m.Index + m.Length)
            {
                coordinate = m.Value;
                return true;
            }
        }

        foreach (Match m in DecimalPairPattern().Matches(text))
        {
            if (charIndex >= m.Index && charIndex < m.Index + m.Length)
            {
                coordinate = m.Value;
                return true;
            }
        }

        return false;
    }

    /// <summary>True if the whole string (trimmed) is / contains a recognizable coordinate token.</summary>
    public static bool ContainsCoordinate(string? text) =>
        !string.IsNullOrWhiteSpace(text) &&
        (UncompressedPattern().IsMatch(text) || DecimalPairPattern().IsMatch(text));

    /// <summary>Extract the first uncompressed APRS lat/lon (plus optional symbol code) from info text.</summary>
    public static bool TryExtractUncompressed(string? text, out string location)
    {
        location = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var m = UncompressedPattern().Match(text);
        if (!m.Success)
            return false;

        location = m.Value;
        return true;
    }

    /// <summary>
    /// Resolve which callsign owns the coordinate click: explicit context first,
    /// then BEACON/RX/TX line patterns, then first callsign-like token in the text.
    /// </summary>
    public static bool TryResolveCallsign(string? text, string? contextCallsign, out string callsign)
    {
        callsign = string.Empty;
        if (!string.IsNullOrWhiteSpace(contextCallsign) &&
            HistoryCallsign.TryNormalizeToken(contextCallsign, out callsign))
            return true;

        if (string.IsNullOrEmpty(text))
            return false;

        var beacon = BeaconCallPattern().Match(text);
        if (beacon.Success && HistoryCallsign.TryNormalizeToken(beacon.Groups[1].Value, out callsign))
            return true;

        var traffic = TrafficCallPattern().Match(text);
        if (traffic.Success && HistoryCallsign.TryNormalizeToken(traffic.Groups[1].Value, out callsign))
            return true;

        // Scan tokens left-to-right for a callsign (skips timestamps / keywords via TryNormalizeToken).
        for (var i = 0; i < text.Length; i++)
        {
            if (!IsScanStart(text, i))
                continue;
            if (HistoryCallsign.TryGetAt(text, i, out callsign))
                return true;
        }

        return false;
    }

    private static bool IsScanStart(string text, int i)
    {
        if (!char.IsLetterOrDigit(text[i]))
            return false;
        return i == 0 || !char.IsLetterOrDigit(text[i - 1]) && text[i - 1] != '-' && text[i - 1] != '*';
    }

    // 4903.50N/07201.75W or 4903.50N/07201.75Wd (optional symbol code)
    [GeneratedRegex(@"\d{4}\.\d{2}[NnSs][/\\]\d{5}\.\d{2}[EeWw][^\s,;:>]*", RegexOptions.CultureInvariant)]
    private static partial Regex UncompressedPattern();

    // 49.058333, -72.029167
    [GeneratedRegex(@"-?\d{1,2}\.\d{3,8}\s*,\s*-?\d{1,3}\.\d{3,8}", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalPairPattern();

    [GeneratedRegex(@"\bBEACON\s+([A-Za-z0-9]{1,6}(?:-\d{1,2})?)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex BeaconCallPattern();

    [GeneratedRegex(@"\b(?:RX|TX)\s+([A-Za-z0-9]{1,6}(?:-\d{1,2})?)\s*>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TrafficCallPattern();
}
