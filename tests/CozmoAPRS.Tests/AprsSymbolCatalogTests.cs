using CozmoAPRS.Protocol;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsSymbolCatalogTests
{
    [Fact]
    public void SymbolsSourceUrl_PointsAtHessuRepo()
    {
        Assert.Equal("https://github.com/hessu/aprs-symbols/", AprsSymbolCatalog.SymbolsSourceUrl);
        Assert.Contains("OH7LZB", AprsSymbolCatalog.SymbolsAuthor, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData('/', '-', "House")]
    [InlineData('/', '>', "Car")]
    [InlineData('\\', 's', "Power Boat")]
    public void Describe_IncludesKnownSymbolName(char table, char code, string expectedName)
    {
        var text = AprsSymbolCatalog.Describe(table, code);
        Assert.Contains(expectedName, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"{table}{code}", text, StringComparison.Ordinal);
    }
}
