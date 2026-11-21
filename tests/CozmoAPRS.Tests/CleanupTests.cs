using CozmoAPRS.Models;
using CozmoAPRS.Services;
using Xunit;

namespace CozmoAPRS.Tests;

public class CleanupTests
{
    private static MessageService CreateService(
        string path,
        IEnumerable<AprsMessage>? messages = null,
        IEnumerable<AprsBeacon>? beacons = null)
    {
        var store = new MessageStoreService(path);
        store.Save(new MessageStoreData
        {
            NextMessageId = 1,
            Messages = messages?.ToList() ?? [],
            Beacons = beacons?.ToList() ?? []
        });
        var settings = TestSettings.Create();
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
            var service = CreateService(
                path,
                messages:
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
                ],
                beacons:
                [
                    new AprsBeacon
                    {
                        Callsign = "N0CALL",
                        Comment = "own-tx-keep",
                        IsOutgoing = true,
                        WasIgated = false,
                        TimestampUtc = t0.AddSeconds(4)
                    },
                    new AprsBeacon
                    {
                        Callsign = "WIDE2",
                        Comment = "igated-beacon-keep",
                        IsOutgoing = false,
                        WasIgated = true,
                        HeardDirect = true,
                        TimestampUtc = t0.AddSeconds(5)
                    },
                    new AprsBeacon
                    {
                        Callsign = "RELAY",
                        Comment = "nonigate-beacon-drop",
                        IsOutgoing = false,
                        WasIgated = false,
                        HeardDirect = false,
                        TimestampUtc = t0.AddSeconds(6)
                    }
                ]);

            var removed = service.CleanupNonIgatedMessages();
            Assert.Equal(2, removed);
            Assert.Equal(3, service.Messages.Count);
            Assert.Equal(2, service.Beacons.Count);
            Assert.DoesNotContain(service.Messages, m => m.Body == "nonigate-drop");
            Assert.DoesNotContain(service.Beacons, b => b.Comment == "nonigate-beacon-drop");
            Assert.Contains(service.Messages, m => m.Body == "direct-keep");
            Assert.Contains(service.Messages, m => m.Body == "outbox-keep");
            Assert.Contains(service.Beacons, b => b.Comment == "own-tx-keep");
            Assert.Contains(service.Beacons, b => b.Comment == "igated-beacon-keep");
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
            var service = CreateService(
                path,
                messages:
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
                ],
                beacons:
                [
                    new AprsBeacon
                    {
                        Callsign = "DIR1",
                        Comment = "direct-beacon-keep",
                        IsOutgoing = false,
                        HeardDirect = true,
                        TimestampUtc = t0.AddSeconds(3)
                    },
                    new AprsBeacon
                    {
                        Callsign = "DIGI1",
                        Comment = "digi-beacon-drop",
                        IsOutgoing = false,
                        HeardDirect = false,
                        TimestampUtc = t0.AddSeconds(4)
                    }
                ]);

            var removed = service.CleanupNotDirectlyHeardMessages();
            Assert.Equal(2, removed);
            Assert.Equal(2, service.Messages.Count);
            Assert.Single(service.Beacons);
            Assert.DoesNotContain(service.Messages, m => m.Body == "digi-drop");
            Assert.DoesNotContain(service.Beacons, b => b.Comment == "digi-beacon-drop");
            Assert.Contains(service.Messages, m => m.Body == "to-me-keep");
            Assert.Contains(service.Beacons, b => b.Comment == "direct-beacon-keep");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void CleanupAll_KeepsDirectInboxOutboxAndOwnTxBeacons()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-clean-all-" + Guid.NewGuid() + ".json");
        try
        {
            var t0 = DateTimeOffset.Parse("2026-11-05T12:00:00Z");
            var service = CreateService(
                path,
                messages:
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
                ],
                beacons:
                [
                    new AprsBeacon
                    {
                        Callsign = "N0CALL",
                        Comment = "own-tx-keep",
                        IsOutgoing = true,
                        TimestampUtc = t0.AddSeconds(3)
                    },
                    new AprsBeacon
                    {
                        Callsign = "WIDE2",
                        Comment = "overheard-beacon-drop",
                        IsOutgoing = false,
                        WasIgated = true,
                        HeardDirect = true,
                        TimestampUtc = t0.AddSeconds(4)
                    },
                    new AprsBeacon
                    {
                        Callsign = "RELAY",
                        Comment = "digi-beacon-drop",
                        IsOutgoing = false,
                        HeardDirect = false,
                        TimestampUtc = t0.AddSeconds(5)
                    }
                ]);

            var removed = service.CleanupAllUnprotectedMessages();
            Assert.Equal(3, removed);
            Assert.Equal(2, service.Messages.Count);
            Assert.Single(service.Beacons);
            Assert.All(service.Messages, m => Assert.True(service.IsRetentionProtected(m)));
            Assert.True(service.Beacons[0].IsOutgoing);
            Assert.Equal("own-tx-keep", service.Beacons[0].Comment);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void CleanupAllBeacons_RemovesEveryBeaconKeepsMessages()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-clean-beacons-" + Guid.NewGuid() + ".json");
        try
        {
            var t0 = DateTimeOffset.Parse("2026-11-05T12:00:00Z");
            var service = CreateService(
                path,
                messages:
                [
                    new AprsMessage
                    {
                        FromCallsign = "AA1AA",
                        ToCallsign = "BB1BB",
                        Body = "msg-keep",
                        IsOutgoing = false,
                        TimestampUtc = t0
                    }
                ],
                beacons:
                [
                    new AprsBeacon
                    {
                        Callsign = "N0CALL",
                        Comment = "own-tx",
                        IsOutgoing = true,
                        TimestampUtc = t0
                    },
                    new AprsBeacon
                    {
                        Callsign = "W1AW",
                        Comment = "heard",
                        IsOutgoing = false,
                        TimestampUtc = t0.AddMinutes(1)
                    }
                ]);

            var removed = service.CleanupAllBeacons();
            Assert.Equal(2, removed);
            Assert.Empty(service.Beacons);
            Assert.Single(service.Messages);
            Assert.Equal("msg-keep", service.Messages[0].Body);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void CleanupMessagesNotInvolvingSelf_KeepsToOrFromOwnCall()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-clean-self-" + Guid.NewGuid() + ".json");
        try
        {
            var t0 = DateTimeOffset.Parse("2026-11-05T12:00:00Z");
            var service = CreateService(
                path,
                messages:
                [
                    new AprsMessage
                    {
                        FromCallsign = "W1AW",
                        ToCallsign = "N0CALL",
                        Body = "to-me-keep",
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
                        FromCallsign = "N0CALL",
                        ToCallsign = "RS0ISS",
                        Body = "own-echo-keep",
                        IsOutgoing = false,
                        HeardDirect = false,
                        TimestampUtc = t0.AddSeconds(2)
                    },
                    new AprsMessage
                    {
                        FromCallsign = "AA1AA",
                        ToCallsign = "BB1BB",
                        Body = "overheard-drop",
                        IsOutgoing = false,
                        TimestampUtc = t0.AddSeconds(3)
                    }
                ],
                beacons:
                [
                    new AprsBeacon
                    {
                        Callsign = "W1AW",
                        Comment = "beacon-untouched",
                        IsOutgoing = false,
                        TimestampUtc = t0
                    }
                ]);

            Assert.True(service.InvolvesOwnCallsign(service.Messages.First(m => m.Body == "to-me-keep")));
            Assert.True(service.InvolvesOwnCallsign(service.Messages.First(m => m.Body == "own-echo-keep")));
            Assert.False(service.InvolvesOwnCallsign(service.Messages.First(m => m.Body == "overheard-drop")));

            var removed = service.CleanupMessagesNotInvolvingSelf();
            Assert.Equal(1, removed);
            Assert.Equal(3, service.Messages.Count);
            Assert.DoesNotContain(service.Messages, m => m.Body == "overheard-drop");
            Assert.Single(service.Beacons);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void CleanupBeaconsOlderThan_RemovesOnlyOlderThanCutoff()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-clean-age-" + Guid.NewGuid() + ".json");
        try
        {
            var now = DateTimeOffset.Parse("2026-11-20T12:00:00Z");
            var service = CreateService(
                path,
                beacons:
                [
                    new AprsBeacon
                    {
                        Callsign = "OLD1",
                        Comment = "8-days-drop",
                        IsOutgoing = false,
                        TimestampUtc = now.AddDays(-8)
                    },
                    new AprsBeacon
                    {
                        Callsign = "N0CALL",
                        Comment = "own-old-drop",
                        IsOutgoing = true,
                        TimestampUtc = now.AddDays(-10)
                    },
                    new AprsBeacon
                    {
                        Callsign = "NEW1",
                        Comment = "2-days-keep",
                        IsOutgoing = false,
                        TimestampUtc = now.AddDays(-2)
                    },
                    new AprsBeacon
                    {
                        Callsign = "EDGE",
                        Comment = "exactly-7-keep",
                        IsOutgoing = false,
                        TimestampUtc = now.AddDays(-7)
                    }
                ]);

            var removed = service.CleanupBeaconsOlderThan(TimeSpan.FromDays(7), utcNow: now);
            Assert.Equal(2, removed);
            Assert.Equal(2, service.Beacons.Count);
            Assert.Contains(service.Beacons, b => b.Comment == "2-days-keep");
            Assert.Contains(service.Beacons, b => b.Comment == "exactly-7-keep");
            Assert.DoesNotContain(service.Beacons, b => b.Comment == "8-days-drop");
            Assert.DoesNotContain(service.Beacons, b => b.Comment == "own-old-drop");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void ListDigipeaterPathsInStore_ReturnsSortedUniqueNormalized()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-clean-digi-list-" + Guid.NewGuid() + ".json");
        try
        {
            var t0 = DateTimeOffset.Parse("2026-11-20T12:00:00Z");
            var service = CreateService(
                path,
                messages:
                [
                    new AprsMessage
                    {
                        FromCallsign = "AA1AA",
                        ToCallsign = "BB1BB",
                        Body = "via-wide",
                        DigipeaterPath = "WIDE1-1*,WIDE2-1",
                        HeardDirect = false,
                        TimestampUtc = t0
                    },
                    new AprsMessage
                    {
                        FromCallsign = "CC1CC",
                        ToCallsign = "DD1DD",
                        Body = "direct",
                        DigipeaterPath = "",
                        HeardDirect = true,
                        TimestampUtc = t0.AddSeconds(1)
                    }
                ],
                beacons:
                [
                    new AprsBeacon
                    {
                        Callsign = "W1AW",
                        Comment = "jupitr",
                        Path = "JUPITR*,WIDE2-1",
                        HeardDirect = false,
                        TimestampUtc = t0
                    }
                ]);

            var digis = service.ListDigipeaterPathsInStore();
            Assert.Equal(["JUPITR", "WIDE1-1", "WIDE2-1"], digis);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void CleanupByDigipeater_RemovesMatchingMessagesAndBeacons()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-clean-digi-" + Guid.NewGuid() + ".json");
        try
        {
            var t0 = DateTimeOffset.Parse("2026-11-20T12:00:00Z");
            var service = CreateService(
                path,
                messages:
                [
                    new AprsMessage
                    {
                        FromCallsign = "AA1AA",
                        ToCallsign = "BB1BB",
                        Body = "wide-drop",
                        DigipeaterPath = "WIDE1-1*,WIDE2-1",
                        HeardDirect = false,
                        TimestampUtc = t0
                    },
                    new AprsMessage
                    {
                        FromCallsign = "CC1CC",
                        ToCallsign = "DD1DD",
                        Body = "jupitr-keep",
                        DigipeaterPath = "JUPITR",
                        HeardDirect = false,
                        TimestampUtc = t0.AddSeconds(1)
                    },
                    new AprsMessage
                    {
                        FromCallsign = "EE1EE",
                        ToCallsign = "FF1FF",
                        Body = "direct-keep",
                        DigipeaterPath = "",
                        HeardDirect = true,
                        TimestampUtc = t0.AddSeconds(2)
                    }
                ],
                beacons:
                [
                    new AprsBeacon
                    {
                        Callsign = "W1AW",
                        Comment = "wide-beacon-drop",
                        Path = "ARISS,WIDE1-1",
                        HeardDirect = false,
                        TimestampUtc = t0
                    },
                    new AprsBeacon
                    {
                        Callsign = "K1ABC",
                        Comment = "other-keep",
                        Path = "WIDE2-1",
                        HeardDirect = false,
                        TimestampUtc = t0.AddSeconds(1)
                    }
                ]);

            var removed = service.CleanupByDigipeater("wide1-1");
            Assert.Equal(2, removed);
            Assert.Equal(2, service.Messages.Count);
            Assert.Single(service.Beacons);
            Assert.DoesNotContain(service.Messages, m => m.Body == "wide-drop");
            Assert.Contains(service.Messages, m => m.Body == "jupitr-keep");
            Assert.Contains(service.Messages, m => m.Body == "direct-keep");
            Assert.DoesNotContain(service.Beacons, b => b.Comment == "wide-beacon-drop");
            Assert.Contains(service.Beacons, b => b.Comment == "other-keep");
            Assert.DoesNotContain(service.ListDigipeaterPathsInStore(), d =>
                string.Equals(d, "WIDE1-1", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
