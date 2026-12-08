using CozmoAPRS.Models.Settings;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsIsConfigViewModelTests
{
    private static AprsIsConfigViewModel.Snapshot BaseSnapshot() => new(
        EnableRfToIgate: false,
        IgateSubmitMode: IgateSubmitMode.DirectOrListedDigis,
        AllowedIgateDigipeaters: "RS0ISS,DP0SNX,BJ1SI",
        LoginCallsign: "",
        Passcode: "12345",
        SelectedServer: "noam.aprs2.net",
        ServerPort: 14580,
        ConnectAutomatically: true,
        ReconnectDelaySeconds: 5,
        LogDebugToHistory: false,
        ServersJoined: "noam.aprs2.net");

    [Fact]
    public void AffectsConnection_TrueForServerPortPasscodeLoginAutoConnect()
    {
        var original = BaseSnapshot();
        Assert.True((original with { SelectedServer = "euro.aprs2.net" }).AffectsConnection(original));
        Assert.True((original with { ServerPort = 10152 }).AffectsConnection(original));
        Assert.True((original with { Passcode = "99999" }).AffectsConnection(original));
        Assert.True((original with { LoginCallsign = "KM7DOS-10" }).AffectsConnection(original));
        Assert.True((original with { ConnectAutomatically = false }).AffectsConnection(original));
    }

    [Fact]
    public void AffectsConnection_FalseForIgateFilterAndDebugOnly()
    {
        var original = BaseSnapshot();
        Assert.False((original with { EnableRfToIgate = false }).AffectsConnection(original));
        Assert.False((original with { IgateSubmitMode = IgateSubmitMode.All }).AffectsConnection(original));
        Assert.False((original with { AllowedIgateDigipeaters = "WIDE1-1" }).AffectsConnection(original));
        Assert.False((original with { LogDebugToHistory = true }).AffectsConnection(original));
        Assert.False((original with { ReconnectDelaySeconds = 10 }).AffectsConnection(original));
    }
}
