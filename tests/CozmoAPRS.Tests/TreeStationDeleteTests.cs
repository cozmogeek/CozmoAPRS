using CozmoAPRS.Models;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class TreeStationDeleteTests
{
    [Fact]
    public void DeleteSelectedStation_RemovesWholeCallsign_EvenWhenListRowSelected()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-station-del-" + Guid.NewGuid() + ".json");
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
                        Body = "One",
                        IsOutgoing = false,
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:00:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "W1AW",
                        ToCallsign = "KM7DOS",
                        Body = "Two",
                        IsOutgoing = false,
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:01:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "K1ABC",
                        ToCallsign = "KM7DOS",
                        Body = "Keep",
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

            var direct = vm.RootNodes.First(n => n.Title == "Direct Inbox");
            var w1aw = direct.Children.Single(c => c.Callsign == "W1AW");
            vm.SelectedNode = w1aw;
            Assert.Equal(2, vm.TrafficListItems.Count);

            // Mimic having a list row highlighted — Delete on the tree must still wipe the station.
            vm.SelectedTrafficItem = vm.TrafficListItems[0];
            Assert.True(vm.DeleteSelectedStationCommand.CanExecute(null));
            vm.DeleteSelectedStationCommand.Execute(null);

            Assert.DoesNotContain(messages.Messages, m => m.FromCallsign == "W1AW");
            Assert.Single(messages.Messages);
            Assert.Equal("Keep", messages.Messages[0].Body);
            Assert.DoesNotContain(direct.Children, c => c.Callsign == "W1AW");
            Assert.Contains(direct.Children, c => c.Callsign == "K1ABC");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void DeleteStationNodeCommand_RemovesOutboxCallsign()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-outbox-del-" + Guid.NewGuid() + ".json");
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
                        Body = "Sent1",
                        IsOutgoing = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:00:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "KM7DOS",
                        ToCallsign = "W1AW",
                        Body = "Sent2",
                        IsOutgoing = true,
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

            var outbox = vm.RootNodes.First(n => n.Title == "Outbox");
            var node = outbox.Children.Single(c => c.Callsign == "W1AW");
            Assert.True(vm.DeleteStationNodeCommand.CanExecute(node));
            vm.DeleteStationNodeCommand.Execute(node);

            Assert.DoesNotContain(messages.Messages, m => m.IsOutgoing);
            Assert.Empty(vm.RootNodes.First(n => n.Title == "Outbox").Children);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void DeleteStationNodeCommand_CannotDeleteGroupHeaders()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "KM7DOS";
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-group-del-" + Guid.NewGuid() + ".json");
        var store = new MessageStoreService(path);
        store.Save(new MessageStoreData());
        var tnc = new KissTncService(settings);
        var aprsIs = new AprsIsService(settings);
        var messages = new MessageService(settings, tnc, aprsIs, store);
        var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

        var group = vm.RootNodes.First(n => n.Title == "Direct Inbox");
        Assert.False(vm.DeleteStationNodeCommand.CanExecute(group));
    }
}
