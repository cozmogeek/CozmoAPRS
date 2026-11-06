using CozmoAPRS.Models.Settings;

namespace CozmoAPRS.Protocol;

/// <summary>
/// Resolves the APRS Config Path into AX.25 digipeater addresses for local TX
/// (messages and beacons). Destination remains the APRS TOCALL; digis are the via path.
/// </summary>
public static class AprsTxPath
{
    /// <summary>
    /// Selected path, else first saved path, else the built-in default.
    /// Empty string is treated as unset (ComboBox editable quirks) rather than intentional direct-only.
    /// </summary>
    public static string Resolve(AprsSettings aprs)
    {
        if (!string.IsNullOrWhiteSpace(aprs.SelectedPath))
            return aprs.SelectedPath.Trim();

        foreach (var saved in aprs.SavedPaths)
        {
            if (!string.IsNullOrWhiteSpace(saved))
                return saved.Trim();
        }

        return AprsSettings.DefaultPaths[0];
    }

    public static IReadOnlyList<Ax25Address> ParseDigipeaters(AprsSettings aprs) =>
        Ax25Codec.ParsePath(Resolve(aprs));
}
