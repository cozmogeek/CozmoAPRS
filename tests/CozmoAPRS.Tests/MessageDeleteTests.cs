using CozmoAPRS.Models;
using CozmoAPRS.Services;
using Xunit;

namespace CozmoAPRS.Tests;

public class MessageDeleteTests
{
    [Fact]
    public void DeleteDirectConversation_RemovesMessages_AndPersists()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-del-" + Guid.NewGuid() + ".json");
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
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:00:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "W1AW",
                        Body = "Hello",
                        IsOutgoing = true,
                        MessageId = "01",
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:01:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "RS0ISS",
                        ToCallsign = "CQ",
                        Body = "Keep me",
                        IsOutgoing = false,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T12:02:00Z")
                    }
                ],
                HistoryLines =
                [
                    new HistoryLineEntry { Text = "2026-11-05 12:00:00Z  RX  W1AW > N0CALL: Hi", Kind = HistoryLineKind.Normal },
                    new HistoryLineEntry { Text = "2026-11-05 12:01:00Z  TX  N0CALL > W1AW: Hello", Kind = HistoryLineKind.OwnSent },
                    new HistoryLineEntry { Text = "2026-11-05 12:02:00Z  RX  RS0ISS > CQ: Keep me", Kind = HistoryLineKind.Normal }
                ]
            });

            // Minimal settings with callsign for Direct Inbox matching.
            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";

            // Build MessageService with a stub TNC/APRS-IS that won't connect.
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);

            Assert.Equal(3, messages.Messages.Count);
            var removed = messages.DeleteDirectConversation("W1AW");
            Assert.Equal(2, removed);
            Assert.Single(messages.Messages);
            Assert.Equal("RS0ISS", messages.Messages[0].FromCallsign);
            Assert.DoesNotContain(messages.HistoryLines, l => l.Text.Contains("W1AW", StringComparison.Ordinal));

            messages.SaveToDisk();
            var reloaded = store.Load();
            Assert.Single(reloaded.Messages);
            Assert.Equal("Keep me", reloaded.Messages[0].Body);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
