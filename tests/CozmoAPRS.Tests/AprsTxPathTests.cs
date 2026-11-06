using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsTxPathTests
{
    [Fact]
    public void Resolve_UsesSelectedPath()
    {
        var aprs = new AprsSettings { SelectedPath = "RS0ISS,WIDE2-1" };
        Assert.Equal("RS0ISS,WIDE2-1", AprsTxPath.Resolve(aprs));
    }

    [Fact]
    public void Resolve_FallsBackWhenSelectedEmpty()
    {
        var aprs = new AprsSettings
        {
            SelectedPath = "  ",
            SavedPaths = ["WIDE1-1", "ARISS"]
        };
        Assert.Equal("WIDE1-1", AprsTxPath.Resolve(aprs));
    }

    [Fact]
    public void ParseDigipeaters_BecomeAx25ViaAddresses()
    {
        var aprs = new AprsSettings { SelectedPath = "ARISS,DP0SNX,BJ1SI" };
        var digis = AprsTxPath.ParseDigipeaters(aprs);
        Assert.Equal(3, digis.Count);
        Assert.Equal("ARISS", digis[0].Display);
        Assert.Equal("DP0SNX", digis[1].Display);
        Assert.Equal("BJ1SI", digis[2].Display);

        var info = AprsCodec.BuildMessageInfo("W1AW", "path check", "01");
        var ax25 = Ax25Codec.EncodeUiFrame(
            Ax25Address.Parse("APRS"),
            Ax25Address.Parse("N0CALL"),
            digis,
            info);
        Assert.True(Ax25Codec.TryDecode(ax25, out var frame));
        Assert.StartsWith("N0CALL>APRS,ARISS,DP0SNX,BJ1SI:", frame!.ToTnc2());
    }

    [Fact]
    public void BuildPositionInfo_IncludesGpsAndComment()
    {
        var info = AprsCodec.BuildPositionInfo("4903.50N/07201.75W-", "Hello ISS");
        var text = System.Text.Encoding.ASCII.GetString(info);
        Assert.Equal("=4903.50N/07201.75W-Hello ISS", text);
    }
}
