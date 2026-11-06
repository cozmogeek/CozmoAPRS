using CozmoAPRS.Models.Settings;

namespace CozmoAPRS.Protocol;

/// <summary>Decide whether an RF-heard packet may be RF→iGated under the configured submit mode.</summary>
public static class IgateSubmitPolicy
{
    public static string DefaultAllowedDigipeaters => IgateSubmitPolicyDefaults.AllowedDigipeaters;

    public static bool Allows(
        IgateSubmitMode mode,
        bool heardDirect,
        string? digipeaterPath,
        string? allowedDigipeatersCsv)
    {
        return mode switch
        {
            IgateSubmitMode.DirectOnly => heardDirect,
            IgateSubmitMode.All => true,
            IgateSubmitMode.DirectOrListedDigis =>
                heardDirect || PathContainsAllowedDigi(digipeaterPath, allowedDigipeatersCsv),
            _ => heardDirect
        };
    }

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
    /// Exact CALL-SSID match, or base-call match when the allow-list entry has no SSID
    /// (so <c>RS0ISS</c> matches <c>RS0ISS-1</c>).
    /// </summary>
    public static bool CallsignsMatch(string pathToken, string allowedCall)
    {
        if (string.Equals(pathToken, allowedCall, StringComparison.OrdinalIgnoreCase))
            return true;

        // Allow-list without SSID → any SSID of that digi.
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

    /// <summary>Strip digipeat '*' and keep CALL or CALL-SSID uppercase.</summary>
    public static string NormalizeCallToken(string token)
    {
        token = token.Trim().TrimEnd('*').ToUpperInvariant();
        // Drop trailing used-flag junk; keep alnum and hyphen only.
        var chars = token.Where(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-').ToArray();
        return new string(chars);
    }
}
