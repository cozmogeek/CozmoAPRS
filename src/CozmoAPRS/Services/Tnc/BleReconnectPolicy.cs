namespace CozmoAPRS.Services.Tnc;

/// <summary>
/// BLE reconnect delay uses the same configured wait as other TNC modes — no exponential backoff.
/// </summary>
public static class BleReconnectPolicy
{
    /// <summary>
    /// Returns the user-configured reconnect delay (clamped). Failure count is ignored
    /// so BLE does not wait longer-and-longer (15/30/60) after drops.
    /// </summary>
    public static int ComputeDelaySeconds(int configuredSeconds, int consecutiveFailures = 0)
    {
        _ = consecutiveFailures;
        return Math.Clamp(configuredSeconds, 0, 3600);
    }
}
