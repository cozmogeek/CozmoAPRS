using CozmoAPRS.Protocol;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsIsServerLineTests
{
    [Theory]
    [InlineData("# logresp N0CALL verified, server T2TEST", AprsIsLogRespKind.Verified)]
    [InlineData("# logresp N0CALL unverified, server T2TEST", AprsIsLogRespKind.Unverified)]
    [InlineData("# logresp N0CALL something odd", AprsIsLogRespKind.Other)]
    [InlineData("N0CALL>APRS:hello", AprsIsLogRespKind.None)]
    public void ClassifyLogResp(string line, AprsIsLogRespKind expected) =>
        Assert.Equal(expected, AprsIsServerLine.ClassifyLogResp(line));

    [Fact]
    public void LooksLikeServerError_DetectsInvalidPass()
    {
        Assert.True(AprsIsServerLine.LooksLikeServerError("# Invalid passcode"));
        Assert.False(AprsIsServerLine.LooksLikeServerError("# logresp N0CALL verified, server X"));
        Assert.False(AprsIsServerLine.LooksLikeServerError("N0CALL>APRS:msg"));
    }

    [Theory]
    [InlineData("# logresp N0CALL verified, server T2RDU", "T2RDU")]
    [InlineData("# logresp N0CALL unverified, server T2TEST", "T2TEST")]
    [InlineData("# logresp W1AW verified, server EURO1", "EURO1")]
    public void TryParseLogRespServer_ExtractsSiteId(string line, string expected)
    {
        Assert.True(AprsIsServerLine.TryParseLogRespServer(line, out var server));
        Assert.Equal(expected, server);
    }

    [Fact]
    public void TryParseLogRespServer_RejectsNonLogresp()
    {
        Assert.False(AprsIsServerLine.TryParseLogRespServer("# server T2RDU alone", out _));
        Assert.False(AprsIsServerLine.TryParseLogRespServer("N0CALL>APRS:hi", out _));
    }

    [Theory]
    [InlineData("# aprsc 2.1.11-g80df3c5 6 Nov 2024 20:15:32 GMT T2RDU 1.2.3.4:14580", true)]
    [InlineData("# APRSC 2.1.4-gabc 1 Jan 2024 00:00:00 GMT NOAM 0.0.0.0:14580", true)]
    [InlineData("# javAPRSSrvr 4.4.0", true)]
    [InlineData("# logresp N0CALL verified, server T2RDU", false)]
    [InlineData("# Invalid passcode", false)]
    [InlineData("N0CALL>APRS:hello", false)]
    public void IsPeriodicStatusComment(string line, bool expected) =>
        Assert.Equal(expected, AprsIsServerLine.IsPeriodicStatusComment(line));

    [Fact]
    public void Keepalive_IsNeverServerError()
    {
        // Even if a version hash accidentally contained "fail", treat as keepalive.
        const string line = "# aprsc 2.1.11-g80df3c5 6 Nov 2024 20:15:32 GMT T2RDU 1.2.3.4:14580";
        Assert.True(AprsIsServerLine.IsPeriodicStatusComment(line));
        Assert.False(AprsIsServerLine.LooksLikeServerError(line));
    }
}
