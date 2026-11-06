using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;
using Xunit;

namespace CozmoAPRS.Tests;

public class IgateSubmitPolicyTests
{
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
    [InlineData("RS0ISS-1*", true)]
    [InlineData("DP0SNX*", true)]
    [InlineData("BJ1SI*", true)]
    [InlineData("WIDE1-1*,WIDE2-1*", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void DirectOrListed_MatchesPathOrDirect(string? path, bool expectedViaPath)
    {
        const string allow = IgateSubmitPolicyDefaults.AllowedDigipeaters;
        Assert.True(IgateSubmitPolicy.Allows(
            IgateSubmitMode.DirectOrListedDigis, heardDirect: true, path, allow));

        Assert.Equal(
            expectedViaPath,
            IgateSubmitPolicy.Allows(
                IgateSubmitMode.DirectOrListedDigis, heardDirect: false, path, allow));
    }

    [Fact]
    public void NormalizeCallToken_StripsStar()
    {
        Assert.Equal("RS0ISS", IgateSubmitPolicy.NormalizeCallToken("rs0iss*"));
        Assert.Equal("DP0SNX-1", IgateSubmitPolicy.NormalizeCallToken("DP0SNX-1*"));
    }
}
