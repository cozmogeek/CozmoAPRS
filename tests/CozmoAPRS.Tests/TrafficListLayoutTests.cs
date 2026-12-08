using CozmoAPRS.Models;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class TrafficListLayoutTests
{
    [Fact]
    public void TreeNodes_AreCallsignOnly_WithoutNestedMessages()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-traffic-list-" + Guid.NewGuid() + ".json");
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
                        ToCallsign = "N0CALL",
                        Body = "Hi",
                        IsOutgoing = false,
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:00:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "W1AW",
                        Body = "Hello",
                        IsOutgoing = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:01:00Z")
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var services = new AppServices(settings, tnc, aprsIs, messages);
            var vm = new MainViewModel(services);

            var direct = vm.RootNodes.First(n => n.Title == "Inbox");
            Assert.NotEmpty(direct.Children);
            Assert.All(direct.Children, c =>
            {
                Assert.Equal("direct", c.NodeKind);
                Assert.Empty(c.Children);
            });

            var w1aw = direct.Children.First(c => c.Callsign == "W1AW");
            vm.SelectedNode = w1aw;
            Assert.True(vm.HasTrafficList);
            // Inbox peer folder: inbound + our replies; Outbox still lists Sent too.
            Assert.Equal(2, vm.TrafficListItems.Count);
            Assert.Contains(vm.TrafficListItems, r => ((AprsMessage)r.Payload).Body == "Hi");
            Assert.Contains(vm.TrafficListItems, r => ((AprsMessage)r.Payload).Body == "Hello");

            var outbox = vm.RootNodes.First(n => n.Title == "Outbox");
            var outboxW1aw = outbox.Children.Single(c => c.Callsign == "W1AW");
            vm.SelectedNode = outboxW1aw;
            Assert.Single(vm.TrafficListItems);
            Assert.Equal("Hello", ((AprsMessage)vm.TrafficListItems[0].Payload).Body);

            vm.SelectedTrafficItem = vm.TrafficListItems[0];
            Assert.True(vm.HasStructuredDetail);
            Assert.Contains(vm.DetailFields, f => f.Label == "Message" && f.Value == "Hello");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void InboxShowsReplies_AndMessagesExcludesOwnCallsign()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-outbox-only-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            store.Save(new MessageStoreData
            {
                Messages =
                [
                    new AprsMessage
                    {
                        FromCallsign = "KM7DOS",
                        ToCallsign = "W1AW",
                        Body = "Sent",
                        IsOutgoing = true,
                        MessageId = "01",
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:00:00Z")
                    },
                    // Digipeated RF echo of our own TX — not Inbox peer traffic, not Messages.
                    new AprsMessage
                    {
                        FromCallsign = "KM7DOS",
                        ToCallsign = "W1AW",
                        Body = "Sent",
                        IsOutgoing = false,
                        MessageId = "01",
                        HeardDirect = false,
                        DigipeaterPath = "WIDE1-1*",
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:00:05Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "W1AW",
                        ToCallsign = "KM7DOS",
                        Body = "Reply",
                        IsOutgoing = false,
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:01:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "K9JKM",
                        ToCallsign = "KO6MBI",
                        Body = "Third party",
                        IsOutgoing = false,
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:02:00Z")
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "KM7DOS";
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

            var direct = vm.RootNodes.First(n => n.Title == "Inbox");
            Assert.Single(direct.Children);
            Assert.Equal("W1AW", direct.Children[0].Callsign);
            vm.SelectedNode = direct.Children[0];
            Assert.Equal(2, vm.TrafficListItems.Count);
            Assert.Contains(vm.TrafficListItems, r => ((AprsMessage)r.Payload).Body == "Reply");
            Assert.Contains(vm.TrafficListItems, r => ((AprsMessage)r.Payload).Body == "Sent" &&
                                                      ((AprsMessage)r.Payload).IsOutgoing);

            var outbox = vm.RootNodes.First(n => n.Title == "Outbox");
            Assert.Contains(outbox.Children, c => c.Callsign == "W1AW");

            var overheard = vm.RootNodes.First(n => n.Title == "Messages");
            Assert.DoesNotContain(overheard.Children, c =>
                c.Callsign is not null &&
                c.Callsign.Contains("KM7DOS", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(overheard.Children, c =>
                c.Callsign is not null &&
                c.Callsign.Contains("K9JKM", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
