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

            var settings = new SettingsService();
            settings.Current.Aprs.Callsign = "N0CALL";
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var services = new AppServices(settings, tnc, aprsIs, messages);
            var vm = new MainViewModel(services);

            var direct = vm.RootNodes.First(n => n.Title == "Direct Inbox");
            Assert.NotEmpty(direct.Children);
            Assert.All(direct.Children, c =>
            {
                Assert.Equal("direct", c.NodeKind);
                Assert.Empty(c.Children);
            });

            var w1aw = direct.Children.First(c => c.Callsign == "W1AW");
            vm.SelectedNode = w1aw;
            Assert.True(vm.HasTrafficList);
            Assert.Equal(2, vm.TrafficListItems.Count);
            // Newest first by default.
            Assert.Equal("Hello", ((AprsMessage)vm.TrafficListItems[0].Payload).Body);

            vm.SelectedTrafficItem = vm.TrafficListItems.First(r => r.Body == "Hi");
            Assert.True(vm.HasStructuredDetail);
            Assert.Contains(vm.DetailFields, f => f.Label == "Message" && f.Value == "Hi");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
