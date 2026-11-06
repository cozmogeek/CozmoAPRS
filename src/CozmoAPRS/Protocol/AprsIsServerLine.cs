using System.Text.RegularExpressions;

namespace CozmoAPRS.Protocol;

public enum AprsIsLogRespKind
{
    None,
    Verified,
    Unverified,
    Other
}

/// <summary>Parse APRS-IS '#' control lines (especially # logresp).</summary>
public static partial class AprsIsServerLine
{
    public static AprsIsLogRespKind ClassifyLogResp(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || line[0] != '#')
            return AprsIsLogRespKind.None;

        var lower = line.ToLowerInvariant();
        if (!lower.Contains("logresp", StringComparison.Ordinal))
            return AprsIsLogRespKind.None;

        if (lower.Contains("unverified", StringComparison.Ordinal))
            return AprsIsLogRespKind.Unverified;
        if (lower.Contains("verified", StringComparison.Ordinal))
            return AprsIsLogRespKind.Verified;
        return AprsIsLogRespKind.Other;
    }

    /// <summary>
    /// Extract the APRS-IS site id from a logresp line, e.g.
    /// <c># logresp N0CALL verified, server T2RDU</c> → <c>T2RDU</c>.
    /// </summary>
    public static bool TryParseLogRespServer(string? line, out string serverName)
    {
        serverName = string.Empty;
        if (string.IsNullOrWhiteSpace(line) || ClassifyLogResp(line) == AprsIsLogRespKind.None)
            return false;

        var match = LogRespServerPattern().Match(line);
        if (!match.Success)
            return false;

        serverName = match.Groups[1].Value.Trim();
        return serverName.Length > 0;
    }

    public static bool LooksLikeServerError(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || line[0] != '#')
            return false;

        var lower = line.ToLowerInvariant();
        if (lower.Contains("logresp", StringComparison.Ordinal))
            return false;

        return lower.Contains("invalid", StringComparison.Ordinal) ||
               lower.Contains("error", StringComparison.Ordinal) ||
               lower.Contains("denied", StringComparison.Ordinal) ||
               lower.Contains("reject", StringComparison.Ordinal) ||
               lower.Contains("fail", StringComparison.Ordinal);
    }

    /// <summary>
    /// Periodic APRS-IS keepalive / software status comments (e.g. <c># aprsc …</c>).
    /// These should not flood the Log pane; they may still pulse the APRS-IS stoplight.
    /// </summary>
    public static bool IsPeriodicStatusComment(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || line[0] != '#')
            return false;

        var lower = line.ToLowerInvariant();
        if (lower.Contains("logresp", StringComparison.Ordinal))
            return false;
        if (LooksLikeServerError(line))
            return false;

        // "# aprsc 2.1.11-g… 6 Nov 2024 20:15:32 GMT T2RDU …"
        if (lower.StartsWith("# aprsc", StringComparison.Ordinal) ||
            lower.Contains(" aprsc ", StringComparison.Ordinal))
            return true;

        // Other common IS server software keepalives / banners.
        if (lower.Contains("javaprssrvr", StringComparison.Ordinal) ||
            lower.StartsWith("# javaprs", StringComparison.Ordinal) ||
            lower.StartsWith("# aprsd", StringComparison.Ordinal) ||
            lower.StartsWith("# aprscode", StringComparison.Ordinal))
            return true;

        return false;
    }

    // "# logresp CALL verified, server T2RDU" / "… unverified, server T2TEST"
    [GeneratedRegex(@"\bserver\s+([A-Za-z0-9._-]+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LogRespServerPattern();
}
