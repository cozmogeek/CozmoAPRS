using CozmoAPRS.Models;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class HideAckMessagesInTrafficTests
{
    [Fact]
    public void PassesAckVisibilityFilter_HidesAckWhenDisabled()
    {
        var ack = new AprsMessage
        {
            FromCallsign = "W1AW",
            ToCallsign = "N0CALL",
            Body = "ack90",
            IsOutgoing = false,
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
        };
        Assert.False(MainViewModel.PassesAckVisibilityFilter(showAckMessages: false, ack));
        Assert.True(MainViewModel.PassesAckVisibilityFilter(showAckMessages: true, ack));

        var normal = new AprsMessage
        {
            FromCallsign = "W1AW",
            ToCallsign = "N0CALL",
            Body = "Hello",
            IsOutgoing = false,
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
        };
        Assert.True(MainViewModel.PassesAckVisibilityFilter(showAckMessages: false, normal));
    }

    [Fact]
    public void ShowAckMessagesInTraffic_DefaultsFalse()
    {
        Assert.False(new AprsSettings().ShowAckMessagesInTraffic);
        var settings = TestSettings.Create();
        Assert.False(new AprsConfigViewModel(settings).ShowAckMessagesInTraffic);
    }

    [Fact]
    public void InboxAndOutbox_HideAckRowsByDefault_CheckmarkStillWorks()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-hide-ack-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            store.Save(new MessageStoreData
            {
                DigipeatedBackfillCompleted = true,
                HistoryLines =
                [
                    new HistoryLineEntry
                    {
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T11:00:00Z"),
                        Text = "seed",
                        Kind = HistoryLineKind.Normal
                    }
                ],
                Messages =
                [
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "KO6MBI",
                        Body = "Hello",
                        MessageId = "90",
                        IsOutgoing = true,
                        Acknowledged = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "KO6MBI",
                        ToCallsign = "N0CALL",
                        Body = "Hi",
                        MessageId = "01",
                        IsOutgoing = false,
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T11:59:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "KO6MBI",
                        ToCallsign = "N0CALL",
                        Body = "ack90",
                        IsOutgoing = false,
                        HeardDirect = false,
                        DigipeaterPath = "WIDE1-1*",
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:05Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "KO6MBI",
                        Body = "ack01",
                        IsOutgoing = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:02Z")
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            Assert.False(settings.Current.Aprs.ShowAckMessagesInTraffic);

            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

            // Store still has both ACK rows.
            Assert.Equal(2, messages.Messages.Count(m => AprsCodec.IsAckOrRejectBody(m.Body)));
            Assert.True(messages.Messages.Single(m => m.MessageId == "90").Acknowledged);

            var inbox = vm.RootNodes.First(r => r.Title.StartsWith("Inbox", StringComparison.Ordinal));
            var peer = inbox.Children.Single(c => c.Callsign == "KO6MBI");
            vm.SelectedNode = peer;
            Assert.DoesNotContain(vm.TrafficListItems, r => AprsCodec.IsAckOrRejectBody(r.Body));
            Assert.Contains(vm.TrafficListItems, r => r.IsOutgoingMessage && r.Body == "Hello" && r.AckMarkKind == "acknowledged");
            Assert.Contains(vm.TrafficListItems, r => !r.IsOutgoingMessage && r.Body == "Hi");

            var outbox = vm.RootNodes.First(r => r.Title == "Outbox");
            var outPeer = outbox.Children.Single(c => c.Callsign == "KO6MBI");
            vm.SelectedNode = outPeer;
            Assert.DoesNotContain(vm.TrafficListItems, r => AprsCodec.IsAckOrRejectBody(r.Body));
            Assert.Contains(vm.TrafficListItems, r => r.Body == "Hello" && r.AckMarkKind == "acknowledged");

            // Opt-in shows ACK rows again.
            settings.Current.Aprs.ShowAckMessagesInTraffic = true;
            typeof(MainViewModel).GetMethod(
                    "RebuildTree",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(vm, null);
            peer = vm.RootNodes.First(r => r.Title.StartsWith("Inbox", StringComparison.Ordinal))
                .Children.Single(c => c.Callsign == "KO6MBI");
            vm.SelectedNode = peer;
            Assert.Contains(vm.TrafficListItems, r => r.Body == "ack90");
            Assert.Contains(vm.TrafficListItems, r => r.Body == "ack01");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void AprsConfigTryApply_PersistsShowAckMessagesInTraffic()
    {
        var settings = TestSettings.Create();
        var vm = new AprsConfigViewModel(settings)
        {
            Callsign = "N0CALL",
            ShowAckMessagesInTraffic = true
        };
        Assert.True(vm.TryApply(out _));
        Assert.True(settings.Current.Aprs.ShowAckMessagesInTraffic);
    }
}
