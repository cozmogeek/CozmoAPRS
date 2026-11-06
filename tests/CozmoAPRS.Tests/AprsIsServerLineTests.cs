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
}
