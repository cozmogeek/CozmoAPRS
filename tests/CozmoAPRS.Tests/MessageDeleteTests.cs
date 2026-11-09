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
            // Only the inbound Direct Inbox message is removed; Outbox Sent stays.
            Assert.Equal(1, removed);
            Assert.Equal(2, messages.Messages.Count);
            Assert.Contains(messages.Messages, m => m.IsOutgoing && m.Body == "Hello");
            Assert.Contains(messages.Messages, m => m.FromCallsign == "RS0ISS");
            Assert.DoesNotContain(messages.HistoryLines, l =>
                l.Text.Contains("W1AW > N0CALL", StringComparison.Ordinal));

            messages.SaveToDisk();
            var reloaded = store.Load();
            Assert.Equal(2, reloaded.Messages.Count);
            Assert.Contains(reloaded.Messages, m => m.Body == "Keep me");
            Assert.Contains(reloaded.Messages, m => m.Body == "Hello" && m.IsOutgoing);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
