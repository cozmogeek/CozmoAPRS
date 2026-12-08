using CozmoAPRS.Models;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class InboxTreeAndReplyTests
{
    [Fact]
    public void RootOrder_IsInboxCqMessagesBeaconsOutbox()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        var tnc = new KissTncService(settings);
        var aprsIs = new AprsIsService(settings);
        var store = new MessageStoreService(
            Path.Combine(Path.GetTempPath(), "cozmoaprs-inbox-order-" + Guid.NewGuid() + ".json"));
        var messages = new MessageService(settings, tnc, aprsIs, store);
        var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

        Assert.Equal(5, vm.RootNodes.Count);
        Assert.Equal("Inbox", vm.RootNodes[0].Title);
        Assert.Equal("group|Inbox", vm.RootNodes[0].StableKey);
        Assert.Equal("cq", vm.RootNodes[1].NodeKind);
        Assert.Equal("Messages", vm.RootNodes[2].Title);
        Assert.Equal("Beacons", vm.RootNodes[3].Title);
        Assert.Equal("Outbox", vm.RootNodes[4].Title);
    }

    [Fact]
    public void ResolveReplyToForTrafficRow_UsesSender()
    {
        var inbound = TrafficListItemViewModel.FromMessage(new AprsMessage
        {
            FromCallsign = "W1AW",
            ToCallsign = "N0CALL",
            Body = "Hi",
            IsOutgoing = false
        });
        Assert.Equal("W1AW", MainViewModel.ResolveReplyToForTrafficRow(inbound));

        var outbound = TrafficListItemViewModel.FromMessage(new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "K9JKM",
            Body = "Ping",
            IsOutgoing = true
        });
        Assert.Equal("K9JKM", MainViewModel.ResolveReplyToForTrafficRow(outbound));

        var beacon = TrafficListItemViewModel.FromBeacon(new AprsBeacon
        {
            Callsign = "RS0ISS",
            Comment = "ARISS"
        });
        Assert.Equal("RS0ISS", MainViewModel.ResolveReplyToForTrafficRow(beacon));
    }
}
