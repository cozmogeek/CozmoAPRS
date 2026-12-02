using CozmoAPRS.Models;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class DirectInboxReplyTests
{
    [Fact]
    public void SelectingDirectInboxMessage_EnablesReplyPrefillFromSender()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-direct-reply-" + Guid.NewGuid() + ".json");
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
                        Body = "Hi there",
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
            var w1aw = direct.Children.Single(c => c.Callsign == "W1AW");
            vm.SelectedNode = w1aw;

            Assert.True(vm.CanReply);
            Assert.Equal("W1AW", vm.ReplyCallsign);

            Assert.NotNull(vm.SelectedTrafficItem);
            vm.SelectedTrafficItem = vm.TrafficListItems[0];
            Assert.True(vm.HasStructuredDetail);
            Assert.True(vm.CanReply);
            Assert.Equal("W1AW", vm.ReplyCallsign);
            Assert.True(vm.ReplyCommand.CanExecute(null));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
