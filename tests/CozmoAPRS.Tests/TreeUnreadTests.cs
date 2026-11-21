using System.Reflection;
using CozmoAPRS.Models;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class TreeUnreadTests
{
    private static void Upsert(MainViewModel vm, object item) =>
        typeof(MainViewModel)
            .GetMethod("UpsertTrafficItem", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(vm, [item]);

    private static MainViewModel CreateVm(string path, IEnumerable<AprsMessage>? seed = null)
    {
        var store = new MessageStoreService(path);
        store.Save(new MessageStoreData
        {
            Messages = seed?.ToList() ?? []
        });
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        var tnc = new KissTncService(settings);
        var aprsIs = new AprsIsService(settings);
        var messages = new MessageService(settings, tnc, aprsIs, store);
        return new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));
    }

    [Fact]
    public void InboundMessage_MarksCallsignUnread()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-unread-mark-" + Guid.NewGuid() + ".json");
        try
        {
            var vm = CreateVm(path);
            var messages = vm.Services.Messages;
            var msg = new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "N0CALL",
                Body = "Hello",
                IsOutgoing = false,
                HeardDirect = true,
                TimestampUtc = DateTimeOffset.Parse("2026-11-20T12:00:00Z")
            };
            messages.Messages.Add(msg);
            Upsert(vm, msg);

            var node = vm.RootNodes.First(n => n.Title == "Direct Inbox")
                .Children.Single(c => c.Callsign == "W1AW");
            Assert.True(node.HasUnread);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void SelectingCallsign_ClearsUnread()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-unread-clear-" + Guid.NewGuid() + ".json");
        try
        {
            var vm = CreateVm(path);
            var messages = vm.Services.Messages;
            var msg = new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "N0CALL",
                Body = "Hello",
                IsOutgoing = false,
                HeardDirect = true,
                TimestampUtc = DateTimeOffset.Parse("2026-11-20T12:00:00Z")
            };
            messages.Messages.Add(msg);
            Upsert(vm, msg);

            var node = vm.RootNodes.First(n => n.Title == "Direct Inbox")
                .Children.Single(c => c.Callsign == "W1AW");
            Assert.True(node.HasUnread);

            vm.SelectedNode = node;
            Assert.False(node.HasUnread);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void NewMessageWhileSelected_KeepsUnreadUntilReselect()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-unread-re-" + Guid.NewGuid() + ".json");
        try
        {
            var t0 = DateTimeOffset.Parse("2026-11-20T12:00:00Z");
            var vm = CreateVm(path, [
                new AprsMessage
                {
                    FromCallsign = "W1AW",
                    ToCallsign = "N0CALL",
                    Body = "First",
                    IsOutgoing = false,
                    HeardDirect = true,
                    TimestampUtc = t0
                },
                new AprsMessage
                {
                    FromCallsign = "K1ABC",
                    ToCallsign = "N0CALL",
                    Body = "Other",
                    IsOutgoing = false,
                    HeardDirect = true,
                    TimestampUtc = t0.AddMinutes(1)
                }
            ]);

            var direct = vm.RootNodes.First(n => n.Title == "Direct Inbox");
            var w1aw = direct.Children.Single(c => c.Callsign == "W1AW");
            var k1abc = direct.Children.Single(c => c.Callsign == "K1ABC");

            vm.SelectedNode = w1aw;
            Assert.False(w1aw.HasUnread);

            var second = new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "N0CALL",
                Body = "While viewing",
                IsOutgoing = false,
                HeardDirect = true,
                TimestampUtc = t0.AddMinutes(2)
            };
            vm.Services.Messages.Messages.Add(second);
            Upsert(vm, second);

            Assert.True(w1aw.HasUnread);
            Assert.Same(w1aw, vm.SelectedNode);

            // Still selected — selecting the same node again must not clear (no StableKey change).
            vm.SelectedNode = w1aw;
            Assert.True(w1aw.HasUnread);

            // Leave and return — clears.
            vm.SelectedNode = k1abc;
            Assert.True(w1aw.HasUnread);
            vm.SelectedNode = w1aw;
            Assert.False(w1aw.HasUnread);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void Outgoing_DoesNotMarkUnread()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-unread-skip-" + Guid.NewGuid() + ".json");
        try
        {
            var vm = CreateVm(path);
            var messages = vm.Services.Messages;

            var outgoing = new AprsMessage
            {
                FromCallsign = "N0CALL",
                ToCallsign = "W1AW",
                Body = "Sent",
                IsOutgoing = true,
                TimestampUtc = DateTimeOffset.Parse("2026-11-20T12:00:00Z")
            };
            messages.Messages.Add(outgoing);
            Upsert(vm, outgoing);

            var outbox = vm.RootNodes.First(n => n.Title == "Outbox")
                .Children.Single(c => c.Callsign == "W1AW");
            Assert.False(outbox.HasUnread);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void Beacon_MarksUnread_ClearsOnSelect_KeepsWhileSelected()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-unread-beacon-" + Guid.NewGuid() + ".json");
        try
        {
            var t0 = DateTimeOffset.Parse("2026-11-20T12:00:00Z");
            var store = new MessageStoreService(path);
            store.Save(new MessageStoreData
            {
                Beacons =
                [
                    new AprsBeacon
                    {
                        Callsign = "W1AW",
                        Comment = "first",
                        HeardDirect = true,
                        TimestampUtc = t0
                    },
                    new AprsBeacon
                    {
                        Callsign = "K1ABC",
                        Comment = "other",
                        HeardDirect = true,
                        TimestampUtc = t0.AddMinutes(1)
                    }
                ]
            });
            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

            var beaconsRoot = vm.RootNodes.First(n => n.Title == "Beacons");
            var w1aw = beaconsRoot.Children.Single(c => c.Callsign == "W1AW");
            var k1abc = beaconsRoot.Children.Single(c => c.Callsign == "K1ABC");

            // Seeded at rebuild — no unread until a new upsert.
            Assert.False(w1aw.HasUnread);

            vm.SelectedNode = w1aw;
            var second = new AprsBeacon
            {
                Callsign = "W1AW",
                Comment = "while viewing",
                HeardDirect = true,
                TimestampUtc = t0.AddMinutes(2)
            };
            messages.Beacons.Add(second);
            Upsert(vm, second);

            Assert.True(w1aw.HasUnread);
            vm.SelectedNode = w1aw;
            Assert.True(w1aw.HasUnread);

            vm.SelectedNode = k1abc;
            vm.SelectedNode = w1aw;
            Assert.False(w1aw.HasUnread);

            var third = new AprsBeacon
            {
                Callsign = "K1ABC",
                Comment = "new",
                HeardDirect = true,
                TimestampUtc = t0.AddMinutes(3)
            };
            messages.Beacons.Add(third);
            Upsert(vm, third);
            Assert.True(k1abc.HasUnread);
            vm.SelectedNode = k1abc;
            Assert.False(k1abc.HasUnread);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void RebuildTree_PreservesUnreadWhileSelected()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-unread-rebuild-" + Guid.NewGuid() + ".json");
        try
        {
            var t0 = DateTimeOffset.Parse("2026-11-20T12:00:00Z");
            var vm = CreateVm(path, [
                new AprsMessage
                {
                    FromCallsign = "W1AW",
                    ToCallsign = "N0CALL",
                    Body = "First",
                    IsOutgoing = false,
                    HeardDirect = true,
                    TimestampUtc = t0
                }
            ]);

            var w1aw = vm.RootNodes.First(n => n.Title == "Direct Inbox")
                .Children.Single(c => c.Callsign == "W1AW");
            vm.SelectedNode = w1aw;

            var second = new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "N0CALL",
                Body = "Second",
                IsOutgoing = false,
                HeardDirect = true,
                TimestampUtc = t0.AddMinutes(1)
            };
            vm.Services.Messages.Messages.Add(second);
            Upsert(vm, second);
            Assert.True(w1aw.HasUnread);

            typeof(MainViewModel)
                .GetMethod("RebuildTree", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(vm, null);

            var restored = vm.RootNodes.First(n => n.Title == "Direct Inbox")
                .Children.Single(c => c.Callsign == "W1AW");
            Assert.True(restored.HasUnread);
            Assert.Equal("direct|W1AW", vm.SelectedNode?.StableKey);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
