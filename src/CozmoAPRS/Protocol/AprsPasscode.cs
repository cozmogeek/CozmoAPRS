using System.Text.RegularExpressions;

namespace CozmoAPRS.Protocol;

/// <summary>
/// APRS-IS passcode generator matching
/// https://github.com/DO3SWW/Web-Aprs-Passcode/blob/master/index.html
/// </summary>
public static partial class AprsPasscode
{
    private const int Seed = 29666; // 0x73E2
    private const int Mask = 32767; // 0x7FFF

    /// <summary>
    /// Compute the numeric APRS-IS passcode for <paramref name="callsign"/>.
    /// Returns false when the callsign is empty or contains characters other than A–Z, 0–9, and '-'.
    /// </summary>
    public static bool TryGenerate(string? callsign, out string passcode)
    {
        passcode = string.Empty;
        if (string.IsNullOrWhiteSpace(callsign))
            return false;

        var cs = callsign.Trim().ToUpperInvariant();
        if (!ValidCallsign().IsMatch(cs))
            return false;

        // Mirror the JS loop: XOR high byte, then low byte (missing odd trailing char → XOR 0).
        var code = Seed;
        for (var i = 0; i < cs.Length; i += 2)
        {
            code ^= cs[i] * 256;
            if (i + 1 < cs.Length)
                code ^= cs[i + 1];
        }

        passcode = (code & Mask).ToString();
        return true;
    }

    [GeneratedRegex("^[A-Z0-9-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidCallsign();
}
