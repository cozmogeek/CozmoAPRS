using CozmoAPRS.Views;
using Xunit;

namespace CozmoAPRS.Tests;

public class HistoryLogFormatterTests
{
    [Theory]
    [InlineData("a\nb\nc", 0, "a")]
    [InlineData("a\nb\nc", 1, "a")]
    [InlineData("a\nb\nc", 2, "b")]
    [InlineData("a\nb\nc", 4, "c")]
    [InlineData("only", 2, "only")]
    public void GetLineAt_ReturnsContainingLine(string text, int index, string expected) =>
        Assert.Equal(expected, HistoryLogFormatter.GetLineAt(text, index));
}
