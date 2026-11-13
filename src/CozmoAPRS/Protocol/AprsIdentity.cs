namespace CozmoAPRS.Protocol;

/// <summary>Station / application identity constants for CozmoAPRS TX.</summary>
public static class AprsIdentity
{
    /// <summary>
    /// Temporary experimental AX.25 destination / app ID tocall used on local TX
    /// until a permanent allocation is published in aprs-deviceid.
    /// </summary>
    public const string TxDestinationTocall = "APZCOZ";

    /// <summary>Friendly name shown for <see cref="TxDestinationTocall"/> before allocation.</summary>
    public const string TxDestinationDisplayName = "CozmoAPRS, temporary";
}
