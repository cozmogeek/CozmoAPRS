namespace CozmoAPRS.Models.Settings;

/// <summary>Which RF-heard packets may be forwarded RF→iGate to APRS-IS.</summary>
public enum IgateSubmitMode
{
    /// <summary>Only packets heard with an empty digipeater path (HeardDirect).</summary>
    DirectOnly = 0,

    /// <summary>Every RF-heard packet (classic unrestricted iGate).</summary>
    All = 1,

    /// <summary>Direct packets, plus packets whose digi path includes an allowed callsign (default for new installs).</summary>
    DirectOrListedDigis = 2
}
