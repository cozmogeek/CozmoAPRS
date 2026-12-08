using CozmoAPRS.Models.Settings;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class GridsquareSettingsTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    [InlineData("CN87", true)]
    [InlineData("cn87", true)]
    [InlineData("AA00", true)]
    [InlineData("RR99", true)]
    [InlineData("CN8", false)]
    [InlineData("CN870", false)]
    [InlineData("SN87", false)] // S > R
    [InlineData("C187", false)]
    [InlineData("CN8A", false)]
    [InlineData("CN-7", false)]
    public void IsValidGridsquare_MatchesMaidenheadFieldPattern(string? value, bool expected) =>
        Assert.Equal(expected, AprsSettings.IsValidGridsquare(value));

    [Fact]
    public void NormalizeGridsquare_UppercasesAndTrims()
    {
        Assert.Equal("CN87", AprsSettings.NormalizeGridsquare(" cn87 "));
        Assert.Equal(string.Empty, AprsSettings.NormalizeGridsquare("  "));
    }

    [Fact]
    public void TryApply_PersistsNormalizedGridsquare()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        var vm = new AprsConfigViewModel(settings)
        {
            Callsign = "N0CALL",
            Gridsquare = "cn87"
        };

        Assert.True(vm.TryApply(out var error), error);
        Assert.Equal("CN87", settings.Current.Aprs.Gridsquare);
    }

    [Fact]
    public void TryApply_RejectsInvalidGridsquare()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        var vm = new AprsConfigViewModel(settings)
        {
            Callsign = "N0CALL",
            Gridsquare = "ZZ99"
        };

        Assert.False(vm.TryApply(out var error));
        Assert.Contains("Gridsquare", error, StringComparison.OrdinalIgnoreCase);
    }
}
