using CozmoAPRS.Models.Settings;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsIsLoginCallsignTests
{
    [Theory]
    [InlineData("KM7DOS", "KM7DOS-10")]
    [InlineData("km7dos-7", "KM7DOS-10")]
    [InlineData("N0CALL", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void BuildDefaultLoginCallsign_UsesBasePlusTen(string? rf, string expected) =>
        Assert.Equal(expected, AprsIsSettings.BuildDefaultLoginCallsign(rf));

    [Fact]
    public void SyncLogin_FillsEmptyWithBaseTen()
    {
        var cfg = new AprsIsSettings { LoginCallsign = "" };
        Assert.True(cfg.SyncLoginCallsignWithRfCallsign(null, "KM7DOS"));
        Assert.Equal("KM7DOS-10", cfg.LoginCallsign);
    }

    [Fact]
    public void SyncLogin_UpdatesWhenStillOnPreviousAutoDefault()
    {
        var cfg = new AprsIsSettings { LoginCallsign = "KM7DOS-10" };
        Assert.True(cfg.SyncLoginCallsignWithRfCallsign("KM7DOS", "W1AW"));
        Assert.Equal("W1AW-10", cfg.LoginCallsign);
    }

    [Fact]
    public void SyncLogin_DoesNotOverwriteCustomOverride()
    {
        var cfg = new AprsIsSettings { LoginCallsign = "KM7DOS-5" };
        Assert.False(cfg.SyncLoginCallsignWithRfCallsign("KM7DOS", "W1AW"));
        Assert.Equal("KM7DOS-5", cfg.LoginCallsign);
    }

    [Fact]
    public void ResolveLoginCallsign_UsesStoredOrAutoDefault()
    {
        var cfg = new AprsIsSettings { LoginCallsign = "KM7DOS-10" };
        Assert.Equal("KM7DOS-10", cfg.ResolveLoginCallsign("KM7DOS"));

        cfg.LoginCallsign = "";
        Assert.Equal("KM7DOS-10", cfg.ResolveLoginCallsign("KM7DOS-7"));
    }

    [Fact]
    public void AprsConfigTryApply_SyncsIsLoginWhenCallsignChanges()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "KM7DOS";
        settings.Current.AprsIs.LoginCallsign = "KM7DOS-10";

        var vm = new AprsConfigViewModel(settings)
        {
            Callsign = "W1AW",
            Location = "4903.50N/07201.75Wd"
        };
        Assert.True(vm.TryApply(out var error), error);
        Assert.Equal("W1AW", settings.Current.Aprs.Callsign);
        Assert.Equal("W1AW-10", settings.Current.AprsIs.LoginCallsign);
    }

    [Fact]
    public void AprsConfigTryApply_KeepsCustomIsLogin()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "KM7DOS";
        settings.Current.AprsIs.LoginCallsign = "KM7DOS-2";

        var vm = new AprsConfigViewModel(settings)
        {
            Callsign = "W1AW",
            Location = "4903.50N/07201.75Wd"
        };
        Assert.True(vm.TryApply(out var error), error);
        Assert.Equal("KM7DOS-2", settings.Current.AprsIs.LoginCallsign);
    }

    [Fact]
    public void AprsIsConfigLoad_ShowsAutoDefaultWhenStoredEmpty()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "KM7DOS";
        settings.Current.AprsIs.LoginCallsign = "";

        var vm = new AprsIsConfigViewModel(settings);
        Assert.Equal("KM7DOS-10", vm.LoginCallsign);
    }
}
