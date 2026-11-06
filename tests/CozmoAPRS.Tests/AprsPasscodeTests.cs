using CozmoAPRS.Protocol;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsPasscodeTests
{
    [Theory]
    [InlineData("N0CALL", "13023")]
    [InlineData("n0call", "13023")]
    [InlineData("N0CALL-7", "8168")]
    [InlineData("W1AW", "25988")]
    [InlineData("DO3SWW", "21417")]
    public void TryGenerate_MatchesWebAprsPasscode(string callsign, string expected)
    {
        Assert.True(AprsPasscode.TryGenerate(callsign, out var code));
        Assert.Equal(expected, code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("N0 CALL")]
    [InlineData("N0CALL!")]
    public void TryGenerate_RejectsInvalid(string? callsign)
    {
        Assert.False(AprsPasscode.TryGenerate(callsign, out var code));
        Assert.Equal(string.Empty, code);
    }
}
