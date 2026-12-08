using System.Reflection;
using CozmoAPRS.Models;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class CqTreeSectionTests
{
    private static void Upsert(MainViewModel vm, object item) =>
        typeof(MainViewModel)
            .GetMethod("UpsertTrafficItem", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(vm, [item]);

    [Fact]
    public void CqMessages_LiveInDedicatedRoot_NotUnderCallsignFolders()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-cq-tree-" + Guid.NewGuid() + ".json");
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
                        ToCallsign = "CQ",
                        Body = "Listening for ISS @ CN87",
                        IsOutgoing = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "W1AW",
                        ToCallsign = "CQ",
                        Body = "Hello CQ @ FN31",
                        IsOutgoing = false,
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:01:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "W1AW",
                        Body = "Private",
                        IsOutgoing = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:02:00Z")
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

            var cq = vm.RootNodes.Single(n => n.NodeKind == "cq");
            Assert.Equal("CQ  (2)", cq.Title);
            Assert.Empty(cq.Children);

            var outbox = vm.RootNodes.First(n => n.Title == "Outbox");
            Assert.DoesNotContain(outbox.Children, c =>
                string.Equals(c.Callsign, "CQ", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(outbox.Children, c => c.Callsign == "W1AW");

            var overheard = vm.RootNodes.First(n => n.Title == "Messages");
            Assert.DoesNotContain(overheard.Children, c =>
                c.Callsign is not null &&
                c.Callsign.Contains("CQ", StringComparison.OrdinalIgnoreCase));

            vm.SelectedNode = cq;
            Assert.Equal(2, vm.TrafficListItems.Count);
            Assert.All(vm.TrafficListItems, r => Assert.True(MainViewModel.IsCqMessage((AprsMessage)r.Payload)));
            Assert.False(vm.CanReply);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void BeaconsWithCqInComment_AlsoAppearUnderCqRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-cq-beacon-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            store.Save(new MessageStoreData
            {
                DigipeatedBackfillCompleted = true,
                HistoryLines =
                [
                    new HistoryLineEntry { Text = "seed", TimestampUtc = DateTimeOffset.Parse("2026-12-07T11:00:00Z") }
                ],
                Messages =
                [
                    new AprsMessage
                    {
                        FromCallsign = "W1AW",
                        ToCallsign = "CQ",
                        Body = "Hello CQ @ FN31",
                        IsOutgoing = false,
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
                    }
                ],
                Beacons =
                [
                    new AprsBeacon
                    {
                        Callsign = "K9JKM",
                        Comment = "CQ ISS from EN61",
                        Location = "4903.50N/07201.75W-",
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:05:00Z")
                    },
                    new AprsBeacon
                    {
                        Callsign = "N0CAL",
                        Comment = "Home QTH",
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:06:00Z")
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

            Assert.True(MainViewModel.IsCqBeacon(messages.Beacons.First(b => b.Callsign == "K9JKM")));
            Assert.False(MainViewModel.IsCqBeacon(messages.Beacons.First(b => b.Callsign == "N0CAL")));

            var cq = vm.RootNodes.Single(n => n.NodeKind == "cq");
            Assert.Equal("CQ  (2)", cq.Title); // 1 To=CQ message + 1 CQ beacon

            vm.SelectedNode = cq;
            Assert.Equal(2, vm.TrafficListItems.Count);
            Assert.Contains(vm.TrafficListItems, r => r.Payload is AprsMessage { ToCallsign: "CQ" });
            Assert.Contains(vm.TrafficListItems, r => r.Payload is AprsBeacon { Callsign: "K9JKM" });

            // Still listed under Beacons as well.
            var beacons = vm.RootNodes.First(n => n.Title == "Beacons");
            Assert.Contains(beacons.Children, c => c.Callsign == "K9JKM");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void UpsertCq_IncrementsRootCount_WithoutOutboxChild()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-cq-upsert-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            // Non-empty history marks LoadedFromDisk so demo seed (which includes To=CQ) is skipped.
            store.Save(new MessageStoreData
            {
                HistoryLines =
                [
                    new HistoryLineEntry { Text = "test", TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z") }
                ]
            });
            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

            var cq = vm.RootNodes.Single(n => n.NodeKind == "cq");
            Assert.Equal("CQ", cq.Title);

            var sent = new AprsMessage
            {
                FromCallsign = "N0CALL",
                ToCallsign = "CQ",
                Body = "CQ test @ CN87",
                IsOutgoing = true,
                TimestampUtc = DateTimeOffset.Parse("2026-12-07T13:00:00Z")
            };
            messages.Messages.Add(sent);
            Upsert(vm, sent);

            Assert.Equal("CQ  (1)", cq.Title);
            Assert.Empty(vm.RootNodes.First(n => n.Title == "Outbox").Children);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
