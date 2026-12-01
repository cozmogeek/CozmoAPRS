namespace CozmoAPRS.ViewModels;

/// <summary>Callsign color in the left traffic tree.</summary>
public enum TreeCallsignHighlight
{
    /// <summary>Default white foreground (no special RF path).</summary>
    None = 0,

    /// <summary>At least one RX packet was heard direct (empty digi path) — green.</summary>
    Direct = 1,

    /// <summary>
    /// Digipeated via a <em>used</em> iGate allow-list digi (e.g. <c>RS0ISS*</c>) — yellow.
    /// Source on the allow list with unused vias is Direct, not this.
    /// </summary>
    ViaAllowList = 2
}
