using System.Globalization;
using System.Text;
using CozmoAPRS.Models;
using CozmoAPRS.Protocol;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsPositionDecoderTests
{
    [Fact]
    public void Uncompressed_DecodesLatLonSymbolAndCourseSpeed()
    {
        Assert.True(AprsPositionDecoder.TryDecode(
            "=4903.50N/07201.75W>088/036Mobile",
            destinationCallsign: "APRS",
            out var pos));
        Assert.NotNull(pos);
        Assert.Equal(AprsPositionFormat.Uncompressed, pos!.Format);
        Assert.Equal('/', pos.SymbolTable);
        Assert.Equal('>', pos.SymbolCode);
        Assert.Equal(88, pos.CourseDegrees);
        Assert.Equal(36, pos.SpeedKnots);
        Assert.Equal("Mobile", pos.Comment);
        Assert.InRange(pos.Latitude, 49.0582, 49.0584);
        Assert.InRange(pos.Longitude, -72.0293, -72.0290);
    }

    [Fact]
    public void Compressed_DecodesKnownBase91Position()
    {
        // Build compressed body for ~49.058333N, 72.029167W with symbol '>' and course/speed.
        // YYYY = 380926*(90-lat), XXXX = 190463*(180+lon)
        var lat = 49.058333;
        var lon = -72.029167;
        var y = (int)Math.Round(380926 * (90 - lat));
        var x = (int)Math.Round(190463 * (180 + lon));
        var body = "/" + ToBase91(y, 4) + ToBase91(x, 4) + ">" +
                   (char)(33 + 22) + // course 88° → 22*4=88
                   (char)(33 + 40) + // approx speed encoding
                   (char)(33 + 0x18); // csT type bits for course/speed (not altitude)

        Assert.True(AprsPositionDecoder.TryDecodeCompressed(body + "hi", out var pos));
        Assert.NotNull(pos);
        Assert.Equal(AprsPositionFormat.Compressed, pos!.Format);
        Assert.InRange(pos.Latitude, 49.05, 49.07);
        Assert.InRange(pos.Longitude, -72.04, -72.01);
        Assert.Equal('>', pos.SymbolCode);
        Assert.Equal("hi", pos.Comment);
    }

    [Fact]
    public void MicE_SpecStyle_DestinationAndInfo()
    {
        // Worked example from APRS Mic-E docs / N4LLZ:
        // dest SU3P0P → 35°30.00′N, west, no +100 offset; M1 En Route
        // info after `: `kX` + 0x1C + `p:t>/`
        var info = "`" + "kX" + (char)0x1C + "p:t>/";
        Assert.True(AprsPositionDecoder.TryDecodeMicE(info, "SU3P0P", out var pos));
        Assert.NotNull(pos);
        Assert.Equal(AprsPositionFormat.MicE, pos!.Format);
        Assert.InRange(pos.Latitude, 35.499, 35.501);
        Assert.InRange(pos.Longitude, -79.001, -78.999);
        Assert.Equal(43, pos.SpeedKnots);
        Assert.Equal(88, pos.CourseDegrees);
        Assert.Equal('>', pos.SymbolCode);
        Assert.Equal('/', pos.SymbolTable);
        Assert.Equal("M1: En Route", pos.MicEMessageType);
    }

    [Fact]
    public void MicE_FromBeaconRawPacket_IssStyle()
    {
        // Destination is Mic-E encoded; path via RS0ISS does not affect decode.
        var info = "`" + "kX" + (char)0x1C + "p:t>/ARISS";
        var beacon = new AprsBeacon
        {
            Callsign = "N0CALL-9",
            Comment = info,
            Destination = "SU3P0P",
            Path = "RS0ISS*",
            RawPacket = $"N0CALL-9>SU3P0P,RS0ISS*:{info}",
            IsOutgoing = false
        };

        Assert.True(AprsPositionDecoder.TryDecodeBeacon(beacon, out var pos));
        Assert.NotNull(pos);
        Assert.Equal(AprsPositionFormat.MicE, pos!.Format);
        Assert.Contains("ARISS", pos.Comment, StringComparison.Ordinal);

        var fields = AprsPacketDetail.BuildBeaconFields(beacon);
        Assert.Contains(fields, f => f.Label == "Lat");
        Assert.Contains(fields, f => f.Label == "Lon");
        Assert.Contains(fields, f => f.Label == "Speed");
        Assert.Contains(fields, f => f.Label == "Symbol" && f.Value.Contains('>', StringComparison.Ordinal));
        Assert.True(AprsPacketDetail.TryGetBeaconSymbol(beacon, out var table, out var code, out var caption));
        Assert.Equal('/', table);
        Assert.Equal('>', code);
        Assert.False(string.IsNullOrWhiteSpace(caption));
    }

    [Fact]
    public void SymbolCatalog_DescribesCommonGlyphs()
    {
        Assert.Contains("Satellite", AprsSymbolCatalog.Describe('/', 'S'), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Car", AprsSymbolCatalog.Describe('/', '>'), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("House", AprsSymbolCatalog.Describe('/', '-'), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Fire", AprsSymbolCatalog.Describe('/', 'd'), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DetailFields_UncompressedIncludesCoords()
    {
        var beacon = new AprsBeacon
        {
            Callsign = "N0CALL",
            Location = "4903.50N/07201.75Wd",
            Comment = "CozmoAPRS",
            Destination = "APRS",
            RawPacket = "N0CALL>APRS:=4903.50N/07201.75WdCozmoAPRS",
            IsOutgoing = true
        };

        var fields = AprsPacketDetail.BuildBeaconFields(beacon);
        Assert.Contains(fields, f => f.Label == "Coords" && f.Value.Contains(',', StringComparison.Ordinal));
        Assert.Contains(fields, f => f.Label == "Format" && f.Value == "Uncompressed");
        Assert.Contains(fields, f => f.Label == "Symbol" && f.Value.Contains('d', StringComparison.Ordinal));
    }

    private static string ToBase91(int value, int width)
    {
        var chars = new char[width];
        for (var i = width - 1; i >= 0; i--)
        {
            chars[i] = (char)(33 + value % 91);
            value /= 91;
        }

        return new string(chars);
    }
}
