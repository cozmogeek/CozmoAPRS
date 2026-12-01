namespace CozmoAPRS.Models.Settings;

/// <summary>Which RF-heard packets may be forwarded RF→iGate to APRS-IS.</summary>
public enum IgateSubmitMode
{
    /// <summary>Only packets heard with an empty digipeater path (HeardDirect).</summary>
    DirectOnly = 0,

    /// <summary>Every RF-heard packet (classic unrestricted iGate).</summary>
    All = 1,

    /// <summary>
    /// Direct packets, plus RF-heard packets whose digi path or AX.25 source matches an
    /// allowed callsign (default RS0ISS/DP0SNX/BJ1SI — covers ISS digipeats and ISS beacons).
    /// </summary>
    DirectOrListedDigis = 2
}
