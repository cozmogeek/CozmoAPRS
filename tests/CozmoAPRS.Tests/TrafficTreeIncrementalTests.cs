using System.Reflection;
using CozmoAPRS.Models;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class TrafficTreeIncrementalTests
{
    private static void Upsert(MainViewModel vm, object item) =>
        typeof(MainViewModel)
            .GetMethod("UpsertTrafficItem", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(vm, [item]);

    [Fact]
    public void UpsertMessage_UpdatesExistingNode_WithoutReplacingInstance()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-tree-inc-" + Guid.NewGuid() + ".json");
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
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

            var direct = vm.RootNodes.First(n => n.Title == "Direct Inbox");
            var node = direct.Children.Single(c => c.Callsign == "W1AW");
            Assert.Equal("W1AW  (1)", node.Title);

            var second = new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "N0CALL",
                Body = "Again",
                IsOutgoing = false,
                HeardDirect = true,
                TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:05:00Z")
            };
            messages.Messages.Add(second);
            Upsert(vm, second);

            Assert.Same(node, direct.Children.Single(c => c.Callsign == "W1AW"));
            Assert.Equal("W1AW  (2)", node.Title);

            vm.SelectedNode = node;
            Assert.Equal(2, vm.TrafficListItems.Count);
            var listBodies = vm.TrafficListItems.Select(r => r.Body).ToList();

            var other = new AprsMessage
            {
                FromCallsign = "K1ABC",
                ToCallsign = "N0CALL",
                Body = "Other",
                IsOutgoing = false,
                HeardDirect = true,
                TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:06:00Z")
            };
            messages.Messages.Add(other);
            Upsert(vm, other);

            // Open conversation's grid must stay put when another callsign arrives.
            Assert.Equal(listBodies, vm.TrafficListItems.Select(r => r.Body));
            Assert.Contains(direct.Children, c => c.Callsign == "K1ABC" && c.Title == "K1ABC  (1)");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void UpsertBeacon_UpdatesCount_OnExistingNode()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-tree-beacon-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            store.Save(new MessageStoreData
            {
                Beacons =
                [
                    new AprsBeacon
                    {
                        Callsign = "W1AW",
                        Location = "4903.50N/07201.75W-",
                        Comment = "home",
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:00:00Z")
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

            var beacons = vm.RootNodes.First(n => n.Title == "Beacons");
            var node = beacons.Children.Single(c => c.Callsign == "W1AW");
            Assert.Equal("W1AW  (1)", node.Title);

            // Symbol decode works even when Avalonia bitmap factory is unavailable in tests.
            Assert.True(CozmoAPRS.Protocol.AprsPacketDetail.TryGetBeaconSymbol(
                messages.Beacons[0], out var table, out var code, out _));
            Assert.Equal('/', table);
            Assert.Equal('-', code);

            var second = new AprsBeacon
            {
                Callsign = "W1AW",
                Location = "4903.50N/07201.75Wd",
                Comment = "move",
                HeardDirect = true,
                TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:10:00Z")
            };
            messages.Beacons.Add(second);
            Upsert(vm, second);

            Assert.Same(node, beacons.Children.Single(c => c.Callsign == "W1AW"));
            Assert.Equal("W1AW  (2)", node.Title);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
