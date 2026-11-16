namespace CozmoAPRS.Protocol;

/// <summary>Station / application identity constants for CozmoAPRS TX.</summary>
public static class AprsIdentity
{
    /// <summary>
    /// Allocated AX.25 destination / app ID tocall used on local TX
    /// (<c>APCZMO</c>). Display names prefer aprs-deviceid when present in cache.
    /// </summary>
    public const string TxDestinationTocall = "APCZMO";

    /// <summary>
    /// Fallback friendly name for <see cref="TxDestinationTocall"/> when the
    /// aprs-deviceid catalog has not yet published an entry.
    /// </summary>
    public const string TxDestinationDisplayName = "CozmoAPRS";
}
