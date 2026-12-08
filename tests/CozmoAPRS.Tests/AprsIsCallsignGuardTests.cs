using CozmoAPRS.Models;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Services;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsIsCallsignGuardTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("N0CALL", false)]
    [InlineData("n0call", false)]
    [InlineData("N0CALL-9", false)]
    [InlineData("KM7DOS", true)]
    [InlineData("km7dos-7", true)]
    public void IsUsableStationCallsign_RejectsBlankAndN0CALL(string? callsign, bool expected) =>
        Assert.Equal(expected, AprsSettings.IsUsableStationCallsign(callsign));

    [Fact]
    public async Task ConnectAsync_DoesNotConnect_WhenCallsignIsN0CALL()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        settings.Current.AprsIs.Passcode = "13023";
        settings.Current.AprsIs.ConnectAutomatically = false;

        var aprsIs = new AprsIsService(settings);
        string? error = null;
        aprsIs.ServerError += (_, msg) => error = msg;

        await aprsIs.ConnectAsync();

        Assert.Equal(ConnectionState.Disconnected, aprsIs.State);
        Assert.False(aprsIs.CanAttemptConnect(out var reason));
        Assert.Contains("N0CALL", reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("N0CALL", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConnectAsync_DoesNotConnect_WhenCallsignEmpty()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "";
        settings.Current.AprsIs.Passcode = "13023";

        var aprsIs = new AprsIsService(settings);
        await aprsIs.ConnectAsync();

        Assert.Equal(ConnectionState.Disconnected, aprsIs.State);
        Assert.False(aprsIs.CanAttemptConnect(out _));
    }

    [Fact]
    public void CanAttemptConnect_RequiresPasscodeToo()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "KM7DOS";
        settings.Current.AprsIs.Passcode = "";

        var aprsIs = new AprsIsService(settings);
        Assert.False(aprsIs.CanAttemptConnect(out var reason));
        Assert.Contains("passcode", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConnectAsync_RaisesClearError_WhenPasscodeMissing()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "KM7DOS";
        settings.Current.AprsIs.Passcode = "";
        settings.Current.AprsIs.ConnectAutomatically = false;

        var aprsIs = new AprsIsService(settings);
        string? error = null;
        aprsIs.ServerError += (_, msg) => error = msg;

        await aprsIs.ConnectAsync();

        Assert.Equal(ConnectionState.Disconnected, aprsIs.State);
        Assert.Contains("passcode", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AprsIsSettings_Defaults_MatchBrandonPrefs()
    {
        var cfg = new AprsIsSettings();
        Assert.False(cfg.EnableRfToIgate);
        Assert.Equal(IgateSubmitMode.DirectOrListedDigis, cfg.IgateSubmitMode);
        Assert.Equal("noam.aprs2.net", cfg.SelectedServer);
        Assert.Contains("noam.aprs2.net", AprsIsSettings.DefaultServers);
        Assert.Equal("noam.aprs2.net", AprsIsSettings.DefaultServers[0]);
    }

    [Fact]
    public void ResolveLoginCallsign_FallsBackToRfBasePlusTen()
    {
        var cfg = new AprsIsSettings { LoginCallsign = "" };
        Assert.Equal("KM7DOS-10", cfg.ResolveLoginCallsign("KM7DOS"));
        Assert.Equal("KM7DOS-10", cfg.ResolveLoginCallsign("km7dos-7"));
    }

    [Fact]
    public void ResolveLoginCallsign_PrefersExplicitLogin()
    {
        var cfg = new AprsIsSettings { LoginCallsign = "km7dos-10" };
        Assert.Equal("KM7DOS-10", cfg.ResolveLoginCallsign("KM7DOS"));
    }
}
