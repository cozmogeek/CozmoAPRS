namespace CozmoAPRS.Models;

/// <summary>UTC timestamps displayed with a trailing Z per design requirement.</summary>
public static class UtcTimestamp
{
    public static DateTimeOffset Now => DateTimeOffset.UtcNow;

    public static string Format(DateTimeOffset utc) =>
        utc.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss") + "Z";

    public static string NowFormatted() => Format(Now);
}
