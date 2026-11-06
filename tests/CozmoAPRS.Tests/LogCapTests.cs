using CozmoAPRS.Models;
using CozmoAPRS.Services;
using Xunit;

namespace CozmoAPRS.Tests;

public class LogCapTests
{
    [Fact]
    public void LoadFromDisk_CapsLogMessagesAndBeacons()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-logcap-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            var history = new List<HistoryLineEntry>();
            var beacons = new List<AprsBeacon>();
            var msgs = new List<AprsMessage>();
            for (var i = 0; i < MessageService.MaxLogLines + 50; i++)
            {
                var ts = DateTimeOffset.Parse("2026-11-05T12:00:00Z").AddSeconds(i);
                history.Add(new HistoryLineEntry
                {
                    Text = $"{ts:yyyy-MM-dd HH:mm:ss}Z  BEACON  b{i}",
                    Kind = HistoryLineKind.Normal,
                    TimestampUtc = ts
                });
                beacons.Add(new AprsBeacon
                {
                    Callsign = "W1AW",
                    Comment = $"b{i}",
                    IsOutgoing = false,
                    TimestampUtc = ts
                });
                msgs.Add(new AprsMessage
                {
                    FromCallsign = "W1AW",
                    ToCallsign = "N0CALL",
                    Body = $"m{i}",
                    IsOutgoing = false,
                    TimestampUtc = ts
                });
            }

            store.Save(new MessageStoreData
            {
                NextMessageId = 1,
                Messages = msgs,
                Beacons = beacons,
                HistoryLines = history
            });

            // Point settings store away from real appdata by constructing MessageService with our store.
            var settings = new SettingsService();
            settings.Current.Aprs.Callsign = "N0CALL";
            var service = new MessageService(settings, new KissTncService(settings), new AprsIsService(settings), store);

            Assert.Equal(MessageService.MaxLogLines, service.HistoryLines.Count);
            Assert.Equal(MessageService.MaxBeacons, service.Beacons.Count);
            Assert.Equal(MessageService.MaxMessages, service.Messages.Count);

            // Keep the newest rows (TakeLast).
            Assert.Contains("b549", service.HistoryLines[^1].Text, StringComparison.Ordinal);
            Assert.Equal("b549", service.Beacons[^1].Comment);
            Assert.Equal("m549", service.Messages[^1].Body);
            Assert.DoesNotContain(service.HistoryLines, l => l.Text.Contains("b0", StringComparison.Ordinal));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
