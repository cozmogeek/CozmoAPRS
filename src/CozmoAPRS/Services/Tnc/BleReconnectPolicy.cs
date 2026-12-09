namespace CozmoAPRS.Services.Tnc;

/// <summary>
/// BLE-specific reconnect delay: floor + exponential backoff so GATT Unreachable
/// is not retried every few seconds.
/// </summary>
public static class BleReconnectPolicy
{
    public const int MinSeconds = 15;
    public const int MaxSeconds = 60;

    public static int ComputeDelaySeconds(int configuredSeconds, int consecutiveFailures)
    {
        var configured = Math.Clamp(configuredSeconds, 0, 3600);
        var floor = Math.Max(configured, MinSeconds);
        var failures = Math.Max(1, consecutiveFailures);
        // 15, 30, 60 (capped) for failures 1, 2, 3+
        var exponential = Math.Min(MaxSeconds, floor * (1 << Math.Min(failures - 1, 2)));
        return Math.Clamp(exponential, MinSeconds, MaxSeconds);
    }
}
