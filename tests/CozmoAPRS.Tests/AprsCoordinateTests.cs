using CozmoAPRS.Protocol;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsCoordinateTests
{
    [Fact]
    public void TryGetAt_UncompressedAprs()
    {
        const string line = "2026-11-05 04:02:00Z  BEACON  RS0ISS: 4903.50N/07201.75W- ARISS @ 2026-11-05 04:02:00Z";
        var idx = line.IndexOf("4903.50N", StringComparison.Ordinal) + 3;
        Assert.True(AprsCoordinate.TryGetAt(line, idx, out var coord));
        Assert.StartsWith("4903.50N/07201.75W", coord, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryGetAt_DecimalPair()
    {
        const string line = "Pos 49.058333, -72.029167 end";
        var idx = line.IndexOf("49.058", StringComparison.Ordinal);
        Assert.True(AprsCoordinate.TryGetAt(line, idx, out var coord));
        Assert.Contains("49.058333", coord);
        Assert.Contains("-72.029167", coord);
    }

    [Fact]
    public void TryResolveCallsign_FromBeaconLine()
    {
        const string line = "2026-11-05 04:02:00Z  BEACON  RS0ISS: 4903.50N/07201.75W- x";
        Assert.True(AprsCoordinate.TryResolveCallsign(line, null, out var call));
        Assert.Equal("RS0ISS", call);
    }

    [Fact]
    public void TryResolveCallsign_PrefersContext()
    {
        const string line = "Location: 4903.50N/07201.75W";
        Assert.True(AprsCoordinate.TryResolveCallsign(line, "N0CALL-9", out var call));
        Assert.Equal("N0CALL-9", call);
    }

    [Fact]
    public void TryExtractUncompressed_FromInfoField()
    {
        Assert.True(AprsCoordinate.TryExtractUncompressed("=4903.50N/07201.75W-CozmoAPRS", out var loc));
        Assert.StartsWith("4903.50N/07201.75W", loc, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildAprsFiMapUrl()
    {
        Assert.Equal(
            "https://aprs.fi/#!call=N0CALL-7",
            HistoryCallsign.BuildAprsFiMapUrl("n0call-7"));
    }

    [Fact]
    public void ToBeacon_CapturesLocation()
    {
        var ax25 = Ax25Codec.EncodeUiFrame(
            Ax25Address.Parse("APRS"),
            Ax25Address.Parse("W1AW"),
            [],
            AprsCodec.BuildPositionInfo("4903.50N/07201.75W-", "Hi"));
        Assert.True(Ax25Codec.TryDecode(ax25, out var decoded));
        var beacon = AprsCodec.ToBeacon(decoded!, AprsCodec.Parse(decoded!.Information));
        Assert.Equal("W1AW", beacon.Callsign);
        Assert.False(string.IsNullOrWhiteSpace(beacon.Location));
        Assert.Contains("4903.50N/07201.75W", beacon.Location!, StringComparison.OrdinalIgnoreCase);
    }
}
