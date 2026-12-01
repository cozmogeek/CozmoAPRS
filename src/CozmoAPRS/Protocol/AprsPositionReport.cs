namespace CozmoAPRS.Protocol;

public enum AprsPositionFormat
{
    Uncompressed,
    Compressed,
    MicE
}

/// <summary>Decoded APRS position (uncompressed, compressed, or Mic-E).</summary>
public sealed class AprsPositionReport
{
    public required AprsPositionFormat Format { get; init; }
    public required double Latitude { get; init; }
    public required double Longitude { get; init; }
    public char SymbolTable { get; init; } = AprsCodec.DefaultSymbolTable;
    public char SymbolCode { get; init; } = AprsCodec.DefaultSymbolCode;
    public double? CourseDegrees { get; init; }
    public double? SpeedKnots { get; init; }
    public double? AltitudeFeet { get; init; }
    public string? Comment { get; init; }
    public string? MicEMessageType { get; init; }

    public string LatitudeDisplay => FormatCoordinate(Latitude, isLat: true);
    public string LongitudeDisplay => FormatCoordinate(Longitude, isLat: false);

    public string DecimalDisplay =>
        $"{Latitude.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)}, " +
        $"{Longitude.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)}";

    public string SymbolKey => $"{SymbolTable}{SymbolCode}";

    private static string FormatCoordinate(double degrees, bool isLat)
    {
        var abs = Math.Abs(degrees);
        var deg = (int)abs;
        var minutes = (abs - deg) * 60.0;
        var hemi = isLat
            ? (degrees >= 0 ? 'N' : 'S')
            : (degrees >= 0 ? 'E' : 'W');
        return isLat
            ? $"{deg:00}{minutes:00.00}{hemi}"
            : $"{deg:000}{minutes:00.00}{hemi}";
    }
}
