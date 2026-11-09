using CozmoAPRS.Models;
using CozmoAPRS.Services;
using Xunit;

namespace CozmoAPRS.Tests;

public class CleanupTests
{
    private static MessageService CreateService(string path, IEnumerable<AprsMessage> messages)
    {
        var store = new MessageStoreService(path);
        store.Save(new MessageStoreData
        {
            NextMessageId = 1,
            Messages = messages.ToList()
        });
        var settings = new SettingsService();
        settings.Current.Aprs.Callsign = "N0CALL";
        return new MessageService(settings, new KissTncService(settings), new AprsIsService(settings), store);
    }

    [Fact]
    public void CleanupNonIgated_RemovesOnlyUnprotectedNonIgated()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-clean-igate-" + Guid.NewGuid() + ".json");
        try
        {
            var t0 = DateTimeOffset.Parse("2026-11-05T12:00:00Z");
            var service = CreateService(path,
            [
                new AprsMessage
                {
                    FromCallsign = "W1AW",
                    ToCallsign = "N0CALL",
                    Body = "direct-keep",
                    IsOutgoing = false,
                    WasIgated = false,
                    TimestampUtc = t0
                },
                new AprsMessage
                {
                    FromCallsign = "N0CALL",
                    ToCallsign = "W1AW",
                    Body = "outbox-keep",
                    IsOutgoing = true,
                    WasIgated = false,
                    TimestampUtc = t0.AddSeconds(1)
                },
                new AprsMessage
                {
                    FromCallsign = "AA1AA",
                    ToCallsign = "BB1BB",
                    Body = "igated-keep",
                    IsOutgoing = false,
                    WasIgated = true,
                    HeardDirect = true,
                    TimestampUtc = t0.AddSeconds(2)
                },
                new AprsMessage
                {
                    FromCallsign = "CC1CC",
                    ToCallsign = "DD1DD",
                    Body = "nonigate-drop",
                    IsOutgoing = false,
                    WasIgated = false,
                    HeardDirect = false,
                    TimestampUtc = t0.AddSeconds(3)
                }
            ]);

            var removed = service.CleanupNonIgatedMessages();
            Assert.Equal(1, removed);
            Assert.Equal(3, service.Messages.Count);
            Assert.DoesNotContain(service.Messages, m => m.Body == "nonigate-drop");
            Assert.Contains(service.Messages, m => m.Body == "direct-keep");
            Assert.Contains(service.Messages, m => m.Body == "outbox-keep");
            Assert.Contains(service.Messages, m => m.Body == "igated-keep");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void CleanupNotDirectlyHeard_RemovesOnlyDigipeatedOverheard()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-clean-direct-" + Guid.NewGuid() + ".json");
        try
        {
            var t0 = DateTimeOffset.Parse("2026-11-05T12:00:00Z");
            var service = CreateService(path,
            [
                new AprsMessage
                {
                    FromCallsign = "W1AW",
                    ToCallsign = "N0CALL",
                    Body = "to-me-keep",
                    IsOutgoing = false,
                    HeardDirect = false,
                    TimestampUtc = t0
                },
                new AprsMessage
                {
                    FromCallsign = "AA1AA",
                    ToCallsign = "BB1BB",
                    Body = "direct-heard-keep",
                    IsOutgoing = false,
                    HeardDirect = true,
                    TimestampUtc = t0.AddSeconds(1)
                },
                new AprsMessage
                {
                    FromCallsign = "CC1CC",
                    ToCallsign = "DD1DD",
                    Body = "digi-drop",
                    IsOutgoing = false,
                    HeardDirect = false,
                    TimestampUtc = t0.AddSeconds(2)
                }
            ]);

            var removed = service.CleanupNotDirectlyHeardMessages();
            Assert.Equal(1, removed);
            Assert.Equal(2, service.Messages.Count);
            Assert.DoesNotContain(service.Messages, m => m.Body == "digi-drop");
            Assert.Contains(service.Messages, m => m.Body == "to-me-keep");
            Assert.Contains(service.Messages, m => m.Body == "direct-heard-keep");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void CleanupAll_KeepsDirectInboxAndOutboxOnly()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-clean-all-" + Guid.NewGuid() + ".json");
        try
        {
            var t0 = DateTimeOffset.Parse("2026-11-05T12:00:00Z");
            var service = CreateService(path,
            [
                new AprsMessage
                {
                    FromCallsign = "W1AW",
                    ToCallsign = "N0CALL",
                    Body = "direct-keep",
                    IsOutgoing = false,
                    TimestampUtc = t0
                },
                new AprsMessage
                {
                    FromCallsign = "N0CALL",
                    ToCallsign = "W1AW",
                    Body = "outbox-keep",
                    IsOutgoing = true,
                    TimestampUtc = t0.AddSeconds(1)
                },
                new AprsMessage
                {
                    FromCallsign = "AA1AA",
                    ToCallsign = "BB1BB",
                    Body = "overheard-drop",
                    IsOutgoing = false,
                    WasIgated = true,
                    HeardDirect = true,
                    TimestampUtc = t0.AddSeconds(2)
                }
            ]);

            var removed = service.CleanupAllUnprotectedMessages();
            Assert.Equal(1, removed);
            Assert.Equal(2, service.Messages.Count);
            Assert.All(service.Messages, m => Assert.True(service.IsRetentionProtected(m)));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
