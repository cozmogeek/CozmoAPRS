namespace CozmoAPRS.Models.Settings;

/// <summary>Defaults shared by settings and <c>IgateSubmitPolicy</c> without a circular reference.</summary>
public static class IgateSubmitPolicyDefaults
{
    /// <summary>ISS (RS0ISS), German ISS digi (DP0SNX), CAS-3H (BJ1SI).</summary>
    public const string AllowedDigipeaters = "RS0ISS,DP0SNX,BJ1SI";
}
