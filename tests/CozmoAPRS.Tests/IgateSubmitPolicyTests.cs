using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;
using Xunit;

namespace CozmoAPRS.Tests;

public class IgateSubmitPolicyTests
{
    private const string Allow = IgateSubmitPolicyDefaults.AllowedDigipeaters;

    [Fact]
    public void DirectOnly_RequiresHeardDirect()
    {
        Assert.True(IgateSubmitPolicy.Allows(IgateSubmitMode.DirectOnly, heardDirect: true, "WIDE1-1", "RS0ISS"));
        Assert.False(IgateSubmitPolicy.Allows(IgateSubmitMode.DirectOnly, heardDirect: false, "RS0ISS*", "RS0ISS"));
    }

    [Fact]
    public void All_AlwaysAllows()
    {
        Assert.True(IgateSubmitPolicy.Allows(IgateSubmitMode.All, false, "WIDE1-1*", "RS0ISS"));
        Assert.True(IgateSubmitPolicy.Allows(IgateSubmitMode.All, true, null, null));
    }

    [Theory]
    [InlineData("RS0ISS*", true)]
    [InlineData("ARISS,RS0ISS", true)]
    [InlineData("RS0ISS-4*", true)]
    [InlineData("DP0SNX*", true)]
    [InlineData("BJ1SI*", true)]
    [InlineData("WIDE1-1*,WIDE2-1*", false)]
    [InlineData("ARISS,SGATE", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void DirectOrListed_MatchesPathOrDirect(string? path, bool expectedViaPath)
    {
        Assert.True(IgateSubmitPolicy.Allows(
            IgateSubmitMode.DirectOrListedDigis, heardDirect: true, path, Allow));

        Assert.Equal(
            expectedViaPath,
            IgateSubmitPolicy.Allows(
                IgateSubmitMode.DirectOrListedDigis, heardDirect: false, path, Allow));
    }

    [Theory]
    [InlineData("RS0ISS", "SGATE", true)]
    [InlineData("RS0ISS-4", "ARISS,SGATE", true)]
    [InlineData("DP0SNX", "WIDE1-1*", true)]
    [InlineData("BJ1SI", "", true)]
    [InlineData("N0CALL", "ARISS,SGATE", false)]
    [InlineData("N0CALL", "WIDE1-1*", false)]
    public void DirectOrListed_MatchesAllowedSource_EvenWithoutPathHit(
        string source, string path, bool expected)
    {
        Assert.Equal(
            expected,
            IgateSubmitPolicy.Allows(
                IgateSubmitMode.DirectOrListedDigis,
                heardDirect: false,
                path,
                Allow,
                sourceCallsign: source));
    }

    [Fact]
    public void AllowsPacket_IssOwnBeacon_SourceRs0issPathSgate()
    {
        // Classic ISS status/position: source is RS0ISS, via is SGATE — not RS0ISS in digis.
        const string tnc2 = "RS0ISS-4>CQ,SGATE:>ARISS - International Space Station";
        Assert.True(IgateSubmitPolicy.AllowsPacket(
            IgateSubmitMode.DirectOrListedDigis, tnc2, Allow));
    }

    [Fact]
    public void AllowsPacket_DigipeatedBeacon_UsedRs0issStar()
    {
        // Terrestrial station digipeated by ISS (used-flag '*').
        const string tnc2 = "N0CALL-9>APRS,RS0ISS*:=4903.50N/07201.75Wdhello";
        Assert.True(IgateSubmitPolicy.AllowsPacket(
            IgateSubmitMode.DirectOrListedDigis, tnc2, Allow));
    }

    [Fact]
    public void AllowsPacket_DigipeatedCompressedMicE_UnusedAndUsedFlags()
    {
        // Unused digi after used ISS hop must not hide the allow-list match.
        const string tnc2 = "N0CALL-7>SU3P0P,RS0ISS*,WIDE2-1:`kX\u001cp:t>/comment";
        Assert.True(IgateSubmitPolicy.AllowsPacket(
            IgateSubmitMode.DirectOrListedDigis, tnc2, Allow));
    }

    [Fact]
    public void AllowsPacket_RejectsTerrestrialWideOnly()
    {
        const string tnc2 = "N0CALL>APRS,WIDE1-1*,WIDE2-1*:=4903.50N/07201.75Wdhi";
        Assert.False(IgateSubmitPolicy.AllowsPacket(
            IgateSubmitMode.DirectOrListedDigis, tnc2, Allow));
    }

    [Fact]
    public void AllowsPacket_DirectEmptyPath_Allows()
    {
        const string tnc2 = "W1AW>APRS:=4903.50N/07201.75WdQTH";
        Assert.True(IgateSubmitPolicy.AllowsPacket(
            IgateSubmitMode.DirectOrListedDigis, tnc2, Allow));
    }

    [Fact]
    public void TryParseTnc2Addresses_SplitsSourceAndPath()
    {
        Assert.True(IgateSubmitPolicy.TryParseTnc2Addresses(
            "AF6DS>APRS,RS0ISS-4*:pos", out var source, out var path));
        Assert.Equal("AF6DS", source);
        Assert.Equal("RS0ISS-4*", path);

        Assert.True(IgateSubmitPolicy.TryParseTnc2Addresses(
            "RS0ISS>CQ,SGATE:>status", out source, out path));
        Assert.Equal("RS0ISS", source);
        Assert.Equal("SGATE", path);

        Assert.True(IgateSubmitPolicy.TryParseTnc2Addresses(
            "W1AW>APRS:direct", out source, out path));
        Assert.Equal("W1AW", source);
        Assert.Equal(string.Empty, path);
    }

    [Fact]
    public void NormalizeCallToken_StripsStar()
    {
        Assert.Equal("RS0ISS", IgateSubmitPolicy.NormalizeCallToken("rs0iss*"));
        Assert.Equal("DP0SNX-1", IgateSubmitPolicy.NormalizeCallToken("DP0SNX-1*"));
    }

    [Fact]
    public void FormatRfIgateSubmitLine_AppendsQarWithIgateCall()
    {
        const string heard = "KM7DOS>APCZMO,RS0ISS*,DP0SNX:=4903.50N\\07201.75W-hi";
        var wire = IgateSubmitPolicy.FormatRfIgateSubmitLine(heard, "KM7DOS");
        Assert.Equal(
            "KM7DOS>APCZMO,RS0ISS*,DP0SNX,qAR,KM7DOS:=4903.50N\\07201.75W-hi",
            wire);
    }

    [Fact]
    public void FormatRfIgateSubmitLine_UsesDistinctLoginSsidForQar()
    {
        // aprsc forces TCPIP*,qAC when FROMCALL==login; login as -10 keeps digi+qAR.
        const string heard = "KM7DOS>APCZMO,RS0ISS*,DP0SNX:=4903.50N\\07201.75W-hi";
        var wire = IgateSubmitPolicy.FormatRfIgateSubmitLine(heard, "KM7DOS-10");
        Assert.Equal(
            "KM7DOS>APCZMO,RS0ISS*,DP0SNX,qAR,KM7DOS-10:=4903.50N\\07201.75W-hi",
            wire);
    }

    [Fact]
    public void FormatRfIgateSubmitLine_RejectsTcpipAndRfonly()
    {
        Assert.Null(IgateSubmitPolicy.FormatRfIgateSubmitLine(
            "KM7DOS>APRS,TCPIP*::CQ       :hi{01", "KM7DOS"));
        Assert.Null(IgateSubmitPolicy.FormatRfIgateSubmitLine(
            "W1AW>APRS,RFONLY:=pos", "KM7DOS"));
    }

    [Fact]
    public void FormatRfIgateSubmitLine_LeavesExistingQConstruct()
    {
        const string already = "W1AW>APRS,WIDE1-1*,qAR,N0CALL-10:=pos";
        Assert.Equal(already, IgateSubmitPolicy.FormatRfIgateSubmitLine(already, "KM7DOS"));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("SGATE,WIDE2-1", false)]
    [InlineData("RS0ISS", false)]
    [InlineData("RS0ISS*", true)]
    [InlineData("RS0ISS*,WIDE2-1", true)]
    [InlineData("WIDE1-1*,WIDE2-1*", true)]
    public void PathHasUsedDigi_RequiresStar(string? path, bool expected) =>
        Assert.Equal(expected, IgateSubmitPolicy.PathHasUsedDigi(path));

    [Theory]
    [InlineData("RS0ISS*", true)]
    [InlineData("RS0ISS-4*", true)]
    [InlineData("RS0ISS,WIDE2-1", false)]
    [InlineData("SGATE,WIDE2-1*", false)]
    [InlineData("WIDE1-1*,RS0ISS*", true)]
    public void PathContainsUsedAllowedDigi_RequiresUsedAllowListHop(string path, bool expected) =>
        Assert.Equal(expected, IgateSubmitPolicy.PathContainsUsedAllowedDigi(path, Allow));
}
