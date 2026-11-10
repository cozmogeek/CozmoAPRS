using System.Reflection;
using CozmoAPRS.Models;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class TreeCallsignHighlightTests
{
    private static TreeCallsignHighlight InvokeMessageHighlight(MainViewModel vm, IEnumerable<AprsMessage> messages) =>
        (TreeCallsignHighlight)typeof(MainViewModel)
            .GetMethod("ResolveMessageHighlight", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(vm, [messages])!;

    private static TreeCallsignHighlight InvokeBeaconHighlight(MainViewModel vm, IEnumerable<AprsBeacon> beacons) =>
        (TreeCallsignHighlight)typeof(MainViewModel)
            .GetMethod("ResolveBeaconHighlight", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(vm, [beacons])!;

    private static MainViewModel CreateVm(string allowList = IgateSubmitPolicyDefaults.AllowedDigipeaters)
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "KM7DOS";
        settings.Current.AprsIs.AllowedIgateDigipeaters = allowList;
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-highlight-" + Guid.NewGuid() + ".json");
        var store = new MessageStoreService(path);
        store.Save(new MessageStoreData());
        var tnc = new KissTncService(settings);
        var aprsIs = new AprsIsService(settings);
        var messages = new MessageService(settings, tnc, aprsIs, store);
        return new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));
    }

    [Fact]
    public void DirectHeard_IsGreenNotBold()
    {
        var vm = CreateVm();
        var highlight = InvokeMessageHighlight(vm,
        [
            new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "KM7DOS",
                Body = "hi",
                HeardDirect = true,
                IsOutgoing = false
            }
        ]);

        Assert.Equal(TreeCallsignHighlight.Direct, highlight);

        var node = new TreeNodeViewModel { Highlight = highlight };
        Assert.NotNull(node.TitleForeground);
        var green = ((Avalonia.Media.SolidColorBrush)node.TitleForeground!).Color;
        Assert.Equal(0x22, green.R);
        Assert.Equal(0xC5, green.G);
        Assert.Equal(0x5E, green.B);
    }

    [Fact]
    public void ViaAllowListDigi_IsYellow()
    {
        var vm = CreateVm();
        var highlight = InvokeMessageHighlight(vm,
        [
            new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "KM7DOS",
                Body = "via iss",
                HeardDirect = false,
                DigipeaterPath = "RS0ISS*",
                IsOutgoing = false
            }
        ]);

        Assert.Equal(TreeCallsignHighlight.ViaAllowList, highlight);

        var node = new TreeNodeViewModel { Highlight = highlight };
        var yellow = ((Avalonia.Media.SolidColorBrush)node.TitleForeground!).Color;
        Assert.Equal(0xEA, yellow.R);
        Assert.Equal(0xB3, yellow.G);
        Assert.Equal(0x08, yellow.B);
    }

    [Fact]
    public void DirectWinsOverAllowList()
    {
        var vm = CreateVm();
        var highlight = InvokeMessageHighlight(vm,
        [
            new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "KM7DOS",
                Body = "via",
                HeardDirect = false,
                DigipeaterPath = "RS0ISS*",
                IsOutgoing = false
            },
            new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "KM7DOS",
                Body = "direct",
                HeardDirect = true,
                IsOutgoing = false
            }
        ]);

        Assert.Equal(TreeCallsignHighlight.Direct, highlight);
    }

    [Fact]
    public void OrdinaryDigiPath_NoHighlight_UsesWhiteForeground()
    {
        var vm = CreateVm();
        var highlight = InvokeMessageHighlight(vm,
        [
            new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "CQ",
                Body = "wide",
                HeardDirect = false,
                DigipeaterPath = "WIDE1-1*,WIDE2-1*",
                IsOutgoing = false
            }
        ]);

        Assert.Equal(TreeCallsignHighlight.None, highlight);
        var node = new TreeNodeViewModel { Highlight = highlight };
        Assert.Equal(Avalonia.Media.Colors.White, ((Avalonia.Media.SolidColorBrush)node.TitleForeground).Color);
    }

    [Fact]
    public void BeaconAllowListSource_UnusedPath_IsGreenDirect()
    {
        var vm = CreateVm();
        var highlight = InvokeBeaconHighlight(vm,
        [
            new AprsBeacon
            {
                Callsign = "RS0ISS",
                Comment = "ARISS",
                HeardDirect = false,
                Path = "SGATE,WIDE2-1",
                IsOutgoing = false
            }
        ]);

        // Source on allow list ≠ digipeated; unused vias → direct/green.
        Assert.Equal(TreeCallsignHighlight.Direct, highlight);
    }

    [Fact]
    public void BeaconViaUsedAllowListDigi_IsYellow()
    {
        var vm = CreateVm();
        var highlight = InvokeBeaconHighlight(vm,
        [
            new AprsBeacon
            {
                Callsign = "N0CALL-9",
                Comment = "via iss",
                HeardDirect = false,
                Path = "RS0ISS*,WIDE2-1",
                IsOutgoing = false
            }
        ]);

        Assert.Equal(TreeCallsignHighlight.ViaAllowList, highlight);
    }

    [Fact]
    public void UnusedAllowListDigiInPath_IsGreenNotYellow()
    {
        var vm = CreateVm();
        var highlight = InvokeMessageHighlight(vm,
        [
            new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "KM7DOS",
                Body = "unused iss hop",
                HeardDirect = false,
                DigipeaterPath = "RS0ISS,WIDE2-1",
                IsOutgoing = false
            }
        ]);

        Assert.Equal(TreeCallsignHighlight.Direct, highlight);
        Assert.False(IgateSubmitPolicy.PathContainsUsedAllowedDigi("RS0ISS,WIDE2-1", IgateSubmitPolicyDefaults.AllowedDigipeaters));
        Assert.True(IgateSubmitPolicy.PathContainsAllowedDigi("RS0ISS,WIDE2-1", IgateSubmitPolicyDefaults.AllowedDigipeaters));
    }

    [Fact]
    public void TreeAppliesYellowAndGreenOnRebuild()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-tree-color-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            store.Save(new MessageStoreData
            {
                Messages =
                [
                    new AprsMessage
                    {
                        FromCallsign = "W1AW",
                        ToCallsign = "KM7DOS",
                        Body = "direct",
                        HeardDirect = true,
                        IsOutgoing = false,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:00:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "K1ABC",
                        ToCallsign = "KM7DOS",
                        Body = "iss",
                        HeardDirect = false,
                        DigipeaterPath = "RS0ISS*",
                        IsOutgoing = false,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:01:00Z")
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "KM7DOS";
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

            var direct = vm.RootNodes.First(n => n.Title == "Direct Inbox");
            Assert.Equal(TreeCallsignHighlight.Direct, direct.Children.Single(c => c.Callsign == "W1AW").Highlight);
            Assert.Equal(TreeCallsignHighlight.ViaAllowList, direct.Children.Single(c => c.Callsign == "K1ABC").Highlight);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
