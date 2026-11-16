using CozmoAPRS.Models;
using CozmoAPRS.Protocol;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsTocallLookupTests
{
    public AprsTocallLookupTests()
    {
        var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var seed = Path.Combine(repo, "src", "CozmoAPRS", "Assets", "aprs-deviceid", "tocalls.yaml");
        Assert.True(File.Exists(seed), seed);
        AprsTocallLookup.ReplaceCatalog(AprsDeviceIdCatalog.ParseYaml(File.ReadAllText(seed)));
    }

    [Theory]
    [InlineData("APK003", "APK003 (Kenwood TH-D72)")]
    [InlineData("APDR16", "APDR16 (APRSdroid)")]
    [InlineData("APDW16", "APDW16 (WB2OSZ DireWolf)")]
    [InlineData("APWW19", "APWW19 (KJ4ERJ APRSIS32)")]
    [InlineData("APRS", "APRS")]
    [InlineData("APCZMO", "APCZMO (CozmoAPRS)")]
    [InlineData("XYZ123", "XYZ123")]
    public void Format_ResolvesKnownAndFallsBack(string tocall, string expected) =>
        Assert.Equal(expected, AprsTocallLookup.Format(tocall));

    [Fact]
    public void Format_PrefersCatalogOverIdentityFallback()
    {
        const string yaml = """
            tocalls:
             - tocall: APCZMO
               vendor: Cozmo
               model: CozmoAPRS
            """;
        AprsTocallLookup.ReplaceCatalog(AprsDeviceIdCatalog.ParseYaml(yaml));
        Assert.Equal("APCZMO (CozmoAPRS)", AprsTocallLookup.Format("APCZMO"));
    }
}

public class AprsPacketDetailTests
{
    public AprsPacketDetailTests()
    {
        var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var seed = Path.Combine(repo, "src", "CozmoAPRS", "Assets", "aprs-deviceid", "tocalls.yaml");
        AprsTocallLookup.ReplaceCatalog(AprsDeviceIdCatalog.ParseYaml(File.ReadAllText(seed)));
    }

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
        Assert.Contains(fields, f => f.Label == "App ID" && f.Value == "APRS");
    }
}

public class AprsIdentityTests
{
    [Fact]
    public void TxDestination_IsAllocatedApczmo()
    {
        Assert.Equal("APCZMO", AprsIdentity.TxDestinationTocall);
        Assert.Equal("CozmoAPRS", AprsIdentity.TxDestinationDisplayName);
    }
}
