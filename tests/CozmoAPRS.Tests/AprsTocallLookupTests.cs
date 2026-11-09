using CozmoAPRS.Models;
using CozmoAPRS.Protocol;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsTocallLookupTests
{
    [Theory]
    [InlineData("APK003", "APK003 (Kenwood TH-D72)")]
    [InlineData("APDR16", "APDR16 (APRSdroid)")]
    [InlineData("APDW16", "APDW16 (Dire Wolf)")]
    [InlineData("APWW19", "APWW19 (APRSISCE/32)")]
    [InlineData("APRS", "APRS (Generic APRS)")]
    [InlineData("XYZ123", "XYZ123")]
    public void Format_ResolvesKnownAndFallsBack(string tocall, string expected) =>
        Assert.Equal(expected, AprsTocallLookup.Format(tocall));
}

public class AprsPacketDetailTests
{
    [Fact]
    public void MessageFields_IncludeFromToBodyPathAndApp()
    {
        var msg = new AprsMessage
        {
            FromCallsign = "W1AW",
            ToCallsign = "N0CALL",
            Body = "Hello",
            MessageId = "01",
            DigipeaterPath = "WIDE1-1",
            Destination = "APK003",
            RawPacket = "W1AW>APK003,WIDE1-1::N0CALL   :Hello{01",
            IsOutgoing = false,
            TimestampUtc = DateTimeOffset.Parse("2026-11-06T12:00:00Z")
        };

        var fields = AprsPacketDetail.BuildMessageFields(msg);
        Assert.Contains(fields, f => f.Label == "From" && f.Value == "W1AW");
        Assert.Contains(fields, f => f.Label == "To" && f.Value == "N0CALL");
        Assert.Contains(fields, f => f.Label == "Message" && f.Value == "Hello");
        Assert.Contains(fields, f => f.Label == "Msg ID" && f.Value == "01");
        Assert.Contains(fields, f => f.Label == "Path" && f.Value == "WIDE1-1");
        Assert.Contains(fields, f => f.Label == "App ID" && f.Value.Contains("Kenwood TH-D72", StringComparison.Ordinal));
        Assert.Equal(msg.RawPacket, AprsPacketDetail.BuildMessageRaw(msg));
    }

    [Fact]
    public void BeaconFields_SplitLocationAndComment()
    {
        var beacon = new AprsBeacon
        {
            Callsign = "N0CALL",
            Location = "4903.50N/07201.75W-",
            Comment = "=4903.50N/07201.75W-CozmoAPRS",
            Path = "ARISS",
            Destination = "APRS",
            IsOutgoing = true,
            TimestampUtc = DateTimeOffset.Parse("2026-11-06T12:00:00Z")
        };

        var fields = AprsPacketDetail.BuildBeaconFields(beacon);
        Assert.Contains(fields, f => f.Label == "Lat" && f.Value.Contains("4903.50N", StringComparison.Ordinal));
        Assert.Contains(fields, f => f.Label == "Lon" && f.Value.Contains("07201.75W", StringComparison.Ordinal));
        Assert.Contains(fields, f => f.Label == "Comment" && f.Value == "CozmoAPRS");
        Assert.Contains(fields, f => f.Label == "App ID" && f.Value.Contains("Generic APRS", StringComparison.Ordinal));
    }
}
