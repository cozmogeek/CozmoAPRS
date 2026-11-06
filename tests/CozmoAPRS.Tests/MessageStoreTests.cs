using CozmoAPRS.Models;
using CozmoAPRS.Services;
using Xunit;

namespace CozmoAPRS.Tests;

public class MessageStoreTests
{
    [Fact]
    public void MessagesJson_RoundTrips_Messages_Beacons_And_History()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-messages-test-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            var data = new MessageStoreData
            {
                NextMessageId = 7,
                Messages =
                [
                    new AprsMessage
                    {
                        FromCallsign = "W1AW",
                        ToCallsign = "N0CALL",
                        Body = "Persisted hello",
                        IsOutgoing = false,
                        MessageId = "01",
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T04:00:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "W1AW",
                        Body = "Reply",
                        IsOutgoing = true,
                        MessageId = "02",
                        Acknowledged = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T04:01:00Z")
                    }
                ],
                Beacons =
                [
                    new AprsBeacon
                    {
                        Callsign = "RS0ISS",
                        Comment = "ARISS",
                        Path = "ARISS",
                        IsOutgoing = false,
                        TimestampUtc = DateTimeOffset.Parse("2026-11-05T04:02:00Z")
                    }
                ],
                HistoryLines =
                [
                    new HistoryLineEntry { Text = "2026-11-05 04:00:00Z  RX  W1AW > N0CALL: Persisted hello", Kind = HistoryLineKind.Normal },
                    new HistoryLineEntry { Text = "2026-11-05 04:01:00Z  TX  N0CALL > W1AW: Reply", Kind = HistoryLineKind.OwnSent },
                    new HistoryLineEntry { Text = "2026-11-05 04:02:00Z  BEACON  RS0ISS: ARISS @ 2026-11-05 04:02:00Z", Kind = HistoryLineKind.Igated }
                ]
            };

            store.Save(data);
            Assert.True(File.Exists(path));

            var loaded = store.Load();
            Assert.Equal(7, loaded.NextMessageId);
            Assert.Equal(2, loaded.Messages.Count);
            Assert.Equal("Persisted hello", loaded.Messages[0].Body);
            Assert.True(loaded.Messages[1].IsOutgoing);
            Assert.True(loaded.Messages[1].Acknowledged);
            Assert.Equal("RS0ISS", loaded.Beacons[0].Callsign);
            Assert.Equal(3, loaded.HistoryLines.Count);
            Assert.Contains("Z", loaded.Messages[0].TimestampDisplay);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
