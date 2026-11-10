namespace CozmoAPRS.ViewModels;

/// <summary>Callsign color in the left traffic tree.</summary>
public enum TreeCallsignHighlight
{
    /// <summary>Default white foreground (no special RF path).</summary>
    None = 0,

    /// <summary>At least one RX packet was heard direct (empty digi path) — green.</summary>
    Direct = 1,

    /// <summary>
    /// Digipeated via an iGate allow-list digi (e.g. RS0ISS) and not also direct — yellow.
    /// </summary>
    ViaAllowList = 2
}
