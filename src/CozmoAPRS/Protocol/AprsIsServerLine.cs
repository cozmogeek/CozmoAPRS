namespace CozmoAPRS.Protocol;

public enum AprsIsLogRespKind
{
    None,
    Verified,
    Unverified,
    Other
}

/// <summary>Parse APRS-IS '#' control lines (especially # logresp).</summary>
public static class AprsIsServerLine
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
}
