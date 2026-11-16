using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace CozmoAPRS.Protocol;

/// <summary>
/// Parsed <c>tocalls.yaml</c> from https://github.com/aprsorg/aprs-deviceid
/// (exact + wildcard destination / app ID lookup).
/// </summary>
public sealed class AprsDeviceIdCatalog
{
    private readonly Dictionary<string, TocallEntry> _exact = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<WildcardEntry> _wildcards = [];

    public static AprsDeviceIdCatalog Empty { get; } = new();

    public int ExactCount => _exact.Count;
    public int WildcardCount => _wildcards.Count;

    public static AprsDeviceIdCatalog ParseYaml(string yaml)
    {
        if (string.IsNullOrWhiteSpace(yaml))
            return Empty;

        var root = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build()
            .Deserialize<DeviceIdRoot>(yaml);

        var catalog = new AprsDeviceIdCatalog();
        if (root?.Tocalls is null)
            return catalog;

        foreach (var row in root.Tocalls)
        {
            if (string.IsNullOrWhiteSpace(row.Tocall))
                continue;

            // Keep original case so lowercase 'n' digit-wildcards survive.
            var pattern = row.Tocall.Trim();
            var entry = new TocallEntry(row.Vendor?.Trim(), row.Model?.Trim());
            if (ContainsWildcard(pattern))
                catalog._wildcards.Add(new WildcardEntry(pattern, entry));
            else
                catalog._exact[pattern.ToUpperInvariant()] = entry;
        }

        // Longest fixed match first: more literal chars, then longer pattern (APXYZ? before APXY??).
        catalog._wildcards.Sort(static (a, b) =>
        {
            var cmp = b.LiteralCount.CompareTo(a.LiteralCount);
            return cmp != 0 ? cmp : b.Pattern.Length.CompareTo(a.Pattern.Length);
        });

        return catalog;
    }

    /// <summary>Exact tocall entry only (no wildcards).</summary>
    public bool TryResolveExact(string? tocall, out string friendlyName)
    {
        friendlyName = string.Empty;
        if (string.IsNullOrWhiteSpace(tocall))
            return false;

        var code = AprsTocallLookup.StripSsid(tocall.Trim().ToUpperInvariant());
        if (code.Length == 0)
            return false;

        if (!_exact.TryGetValue(code, out var exact))
            return false;

        friendlyName = FormatFriendly(exact);
        return true;
    }

    public bool TryResolve(string? tocall, out string friendlyName)
    {
        if (TryResolveExact(tocall, out friendlyName))
            return true;

        friendlyName = string.Empty;
        if (string.IsNullOrWhiteSpace(tocall))
            return false;

        var code = AprsTocallLookup.StripSsid(tocall.Trim().ToUpperInvariant());
        if (code.Length == 0)
            return false;

        foreach (var wild in _wildcards)
        {
            if (!MatchesWildcard(code, wild.Pattern))
                continue;
            friendlyName = FormatFriendly(wild.Entry);
            return true;
        }

        return false;
    }

    public static string FormatFriendly(string? vendor, string? model) =>
        FormatFriendly(new TocallEntry(vendor, model));

    private static string FormatFriendly(TocallEntry entry)
    {
        var vendor = entry.Vendor ?? string.Empty;
        var model = entry.Model ?? string.Empty;
        var vendorUseless = string.IsNullOrWhiteSpace(vendor) ||
                            vendor.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
                            vendor.Equals("Open Source", StringComparison.OrdinalIgnoreCase);

        if (vendorUseless)
            return model.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ? string.Empty : model;

        if (string.IsNullOrWhiteSpace(model) || model.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            return vendor;

        if (model.Contains(vendor, StringComparison.OrdinalIgnoreCase))
            return model;

        return $"{vendor} {model}";
    }

    /// <summary>True when the pattern uses <c>?</c>, <c>*</c>, or digit wildcard <c>n</c>.</summary>
    public static bool ContainsWildcard(string pattern) =>
        pattern.IndexOfAny(['?', '*']) >= 0 || pattern.Contains('n');

    /// <summary>
    /// Match deviceid wildcards: <c>?</c>/<c>*</c> = any character, <c>n</c> = digit.
    /// <paramref name="code"/> is uppercased; <paramref name="pattern"/> keeps YAML case.
    /// </summary>
    public static bool MatchesWildcard(string code, string pattern)
    {
        if (code.Length != pattern.Length)
            return false;

        for (var i = 0; i < pattern.Length; i++)
        {
            var p = pattern[i];
            var c = code[i];
            if (p is '?' or '*')
                continue;
            if (p == 'n')
            {
                if (c is < '0' or > '9')
                    return false;
                continue;
            }

            if (char.ToUpperInvariant(p) != c)
                return false;
        }

        return true;
    }

    private sealed class DeviceIdRoot
    {
        public List<TocallYaml>? Tocalls { get; set; }
    }

    private sealed class TocallYaml
    {
        public string? Tocall { get; set; }
        public string? Vendor { get; set; }
        public string? Model { get; set; }
    }

    private readonly record struct TocallEntry(string? Vendor, string? Model);

    private sealed class WildcardEntry
    {
        public WildcardEntry(string pattern, TocallEntry entry)
        {
            Pattern = pattern;
            Entry = entry;
            LiteralCount = 0;
            foreach (var ch in pattern)
            {
                if (ch is not ('?' or '*' or 'n'))
                    LiteralCount++;
            }
        }

        public string Pattern { get; }
        public TocallEntry Entry { get; }
        public int LiteralCount { get; }
    }
}
