using CozmoAPRS.Models;
using CozmoAPRS.Services;
using Xunit;

namespace CozmoAPRS.Tests;

public class LogCapTests
{
    [Fact]
    public void LoadFromDisk_CapsLogAndBeacons_AndOverheardMessages()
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
                // Overheard (not to me, not my TX) — these remain cap targets.
                msgs.Add(new AprsMessage
                {
                    FromCallsign = "W1AW",
                    ToCallsign = "CQ",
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

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var service = new MessageService(settings, new KissTncService(settings), new AprsIsService(settings), store);

            Assert.Equal(MessageService.MaxLogLines, service.HistoryLines.Count);
            Assert.Equal(MessageService.MaxBeacons, service.Beacons.Count);
            Assert.Equal(MessageService.MaxMessages, service.Messages.Count);

            Assert.Contains("b549", service.HistoryLines[^1].Text, StringComparison.Ordinal);
            Assert.Equal("b549", service.Beacons[^1].Comment);
            Assert.Equal("m549", service.Messages[^1].Body);
            Assert.DoesNotContain(service.HistoryLines, l => l.Text.Contains("b0", StringComparison.Ordinal));
            Assert.DoesNotContain(service.Messages, m => m.Body == "m0");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void Cap_DoesNotRemoveOutboxOrDirectInbox()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-retain-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            var t0 = DateTimeOffset.Parse("2026-11-05T12:00:00Z");
            var msgs = new List<AprsMessage>
            {
                new()
                {
                    FromCallsign = "W1AW",
                    ToCallsign = "N0CALL",
                    Body = "direct-keep",
                    IsOutgoing = false,
                    HeardDirect = true,
                    TimestampUtc = t0
                },
                new()
                {
                    FromCallsign = "N0CALL",
                    ToCallsign = "W1AW",
                    Body = "outbox-keep",
                    IsOutgoing = true,
                    TimestampUtc = t0.AddSeconds(1)
                }
            };

            for (var i = 0; i < MessageService.MaxMessages + 25; i++)
            {
                msgs.Add(new AprsMessage
                {
                    FromCallsign = "AA1AA",
                    ToCallsign = "BB1BB",
                    Body = $"overheard-{i}",
                    IsOutgoing = false,
                    TimestampUtc = t0.AddSeconds(10 + i)
                });
            }

            store.Save(new MessageStoreData
            {
                NextMessageId = 1,
                Messages = msgs
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var service = new MessageService(settings, new KissTncService(settings), new AprsIsService(settings), store);

            Assert.True(service.IsRetentionProtected(service.Messages.First(m => m.Body == "direct-keep")));
            Assert.True(service.IsRetentionProtected(service.Messages.First(m => m.Body == "outbox-keep")));
            Assert.Contains(service.Messages, m => m.Body == "direct-keep");
            Assert.Contains(service.Messages, m => m.Body == "outbox-keep");
            Assert.DoesNotContain(service.Messages, m => m.Body == "overheard-0");
            Assert.Equal(MessageService.MaxMessages, service.Messages.Count);
            Assert.Equal(MessageService.MaxMessages - 2, service.Messages.Count(m => !service.IsRetentionProtected(m)));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void Cap_AllowsTotalAboveMax_WhenOnlyProtectedRemain()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-prot-over-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            var t0 = DateTimeOffset.Parse("2026-11-05T12:00:00Z");
            var msgs = new List<AprsMessage>();
            for (var i = 0; i < MessageService.MaxMessages + 40; i++)
            {
                msgs.Add(new AprsMessage
                {
                    FromCallsign = "N0CALL",
                    ToCallsign = "W1AW",
                    Body = $"sent-{i}",
                    IsOutgoing = true,
                    TimestampUtc = t0.AddSeconds(i)
                });
            }

            store.Save(new MessageStoreData
            {
                NextMessageId = 1,
                Messages = msgs
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var service = new MessageService(settings, new KissTncService(settings), new AprsIsService(settings), store);

            Assert.Equal(MessageService.MaxMessages + 40, service.Messages.Count);
            Assert.All(service.Messages, m => Assert.True(service.IsRetentionProtected(m)));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void IsRetentionProtected_OnlyOutboxAndAddressedToMe()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-prot-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL-7";
            var service = new MessageService(settings, new KissTncService(settings), new AprsIsService(settings), store);

            Assert.True(service.IsRetentionProtected(new AprsMessage
            {
                FromCallsign = "N0CALL-7",
                ToCallsign = "W1AW",
                Body = "tx",
                IsOutgoing = true
            }));
            Assert.True(service.IsRetentionProtected(new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "N0CALL-7",
                Body = "to me",
                IsOutgoing = false
            }));
            // Direct Inbox / CallsignsMatch require CALL-SSID equality (not bare base call).
            Assert.False(service.IsRetentionProtected(new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "N0CALL",
                Body = "different ssid",
                IsOutgoing = false
            }));
            Assert.False(service.IsRetentionProtected(new AprsMessage
            {
                FromCallsign = "W1AW",
                ToCallsign = "CQ",
                Body = "overheard",
                IsOutgoing = false
            }));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
