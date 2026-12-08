using CozmoAPRS.Models;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class OutboxResendTests
{
    [Fact]
    public void OutboxRow_IsOutgoingMessage_True_InboxFalse()
    {
        var tx = TrafficListItemViewModel.FromMessage(new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "W1AW",
            Body = "Hello again",
            IsOutgoing = true,
            TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:00:00Z")
        });
        var rx = TrafficListItemViewModel.FromMessage(new AprsMessage
        {
            FromCallsign = "W1AW",
            ToCallsign = "N0CALL",
            Body = "Hi",
            IsOutgoing = false,
            TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:01:00Z")
        });

        Assert.True(tx.IsOutgoingMessage);
        Assert.False(rx.IsOutgoingMessage);
    }

    [Fact]
    public void SendMessageViewModel_PrefillsToAndBody_ForResend()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        var tnc = new KissTncService(settings);
        var aprsIs = new AprsIsService(settings);
        var store = new MessageStoreService(
            Path.Combine(Path.GetTempPath(), "cozmoaprs-resend-vm-" + Guid.NewGuid() + ".json"));
        var messages = new MessageService(settings, tnc, aprsIs, store);

        var vm = new SendMessageViewModel(settings, messages, "w1aw", "Hello again");
        Assert.Equal("W1AW", vm.ToCallsign);
        Assert.Equal("Hello again", vm.Body);
    }

    [Fact]
    public void TreeOutboxNode_CanResendLast_True_DirectInboxFalse()
    {
        var outbox = new TreeNodeViewModel
        {
            Title = "W1AW",
            NodeKind = "outbox-call",
            Callsign = "W1AW",
            StableKey = "outbox-call|W1AW"
        };
        var direct = new TreeNodeViewModel
        {
            Title = "W1AW",
            NodeKind = "direct",
            Callsign = "W1AW",
            StableKey = "direct|W1AW"
        };
        Assert.True(outbox.CanResendLast);
        Assert.False(direct.CanResendLast);
    }

    [Fact]
    public void MainViewModel_CanResend_OnlyOutgoingTrafficRow()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-outbox-resend-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            store.Save(new MessageStoreData
            {
                Messages =
                [
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "W1AW",
                        Body = "Ping",
                        IsOutgoing = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:00:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "W1AW",
                        ToCallsign = "N0CALL",
                        Body = "Pong",
                        IsOutgoing = false,
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:01:00Z")
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

            var outbox = vm.RootNodes.First(n => n.Title == "Outbox");
            var outboxW1aw = outbox.Children.Single(c => c.Callsign == "W1AW");
            Assert.True(outboxW1aw.CanResendLast);
            vm.SelectedNode = outboxW1aw;
            var txRow = vm.TrafficListItems.Single();
            Assert.True(vm.CanResendOutboxMessage(txRow));

            var direct = vm.RootNodes.First(n => n.Title == "Inbox");
            var directW1aw = direct.Children.Single(c => c.Callsign == "W1AW");
            Assert.False(directW1aw.CanResendLast);
            vm.SelectedNode = directW1aw;
            // Inbox peer folder includes inbound + our replies; only TX rows are re-sendable.
            Assert.True(vm.TrafficListItems.Count >= 2);
            var rxRow = vm.TrafficListItems.Single(r => !r.IsOutgoingMessage);
            Assert.False(vm.CanResendOutboxMessage(rxRow));
            var inboxTx = vm.TrafficListItems.Single(r => r.IsOutgoingMessage);
            Assert.True(vm.CanResendOutboxMessage(inboxTx));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
