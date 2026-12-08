using CozmoAPRS.Models;
using CozmoAPRS.Protocol;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class MessageDigipeatedCheckmarkTests
{
    [Fact]
    public void MarkDigipeatedFromOwnEcho_MatchesSentByPeerAndId()
    {
        var messages = CreateService();
        var sent = AddSent(messages, "KO6MBI", "Hello", "90", "2026-12-07T12:00:00Z");

        var marked = messages.MarkDigipeatedFromOwnEcho(OwnDigiEcho(
            to: "KO6MBI",
            body: "Hello",
            messageId: "90",
            heardAt: "2026-12-07T12:00:08Z",
            path: "RS0ISS*"));

        Assert.Same(sent, marked);
        Assert.True(sent.Digipeated);
        Assert.False(sent.Acknowledged);

        // Already digipeated — no second hit.
        Assert.Null(messages.MarkDigipeatedFromOwnEcho(OwnDigiEcho(
            to: "KO6MBI",
            body: "Hello",
            messageId: "90",
            heardAt: "2026-12-07T12:00:10Z",
            path: "RS0ISS*")));
    }

    [Fact]
    public void MarkDigipeatedFromOwnEcho_IgnoresDirectSelfHear_WithoutUsedDigi()
    {
        var messages = CreateService();
        var sent = AddSent(messages, "KO6MBI", "Hello", "90", "2026-12-07T12:00:00Z");

        Assert.Null(messages.MarkDigipeatedFromOwnEcho(new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "KO6MBI",
            Body = "Hello",
            MessageId = "90",
            IsOutgoing = false,
            HeardDirect = true,
            DigipeaterPath = null,
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:05Z")
        }));
        Assert.False(sent.Digipeated);

        // Unused vias only (no *) — not digipeated.
        Assert.Null(messages.MarkDigipeatedFromOwnEcho(new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "KO6MBI",
            Body = "Hello",
            MessageId = "90",
            IsOutgoing = false,
            HeardDirect = false,
            DigipeaterPath = "WIDE1-1,WIDE2-1",
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:05Z")
        }));
        Assert.False(sent.Digipeated);
    }

    [Fact]
    public void MarkDigipeatedFromOwnEcho_IgnoresWeekLaterEcho_AfterIdWrap()
    {
        var messages = CreateService();
        var oldSent = AddSent(messages, "KO6MBI", "Old", "90", "2026-11-01T12:00:00Z");

        Assert.Null(messages.MarkDigipeatedFromOwnEcho(OwnDigiEcho(
            to: "KO6MBI",
            body: "Old",
            messageId: "90",
            heardAt: "2026-11-08T12:00:00Z",
            path: "RS0ISS*")));
        Assert.False(oldSent.Digipeated);
    }

    [Fact]
    public void MarkDigipeatedFromOwnEcho_PrefersNewestNotYetDigipeated()
    {
        var messages = CreateService();
        var older = AddSent(messages, "KO6MBI", "First", "90", "2026-12-07T10:00:00Z");
        var newer = AddSent(messages, "KO6MBI", "Second", "90", "2026-12-07T11:00:00Z");

        var marked = messages.MarkDigipeatedFromOwnEcho(OwnDigiEcho(
            to: "KO6MBI",
            body: "Second",
            messageId: "90",
            heardAt: "2026-12-07T11:05:00Z",
            path: "RS0ISS*"));

        Assert.Same(newer, marked);
        Assert.True(newer.Digipeated);
        Assert.False(older.Digipeated);
    }

    [Fact]
    public void MarkDigipeatedFromOwnEcho_MatchesBodyWhenNoMessageId()
    {
        var messages = CreateService();
        var sent = AddSent(messages, "W1AW", "CQ test", null, "2026-12-07T12:00:00Z");

        var marked = messages.MarkDigipeatedFromOwnEcho(OwnDigiEcho(
            to: "W1AW",
            body: "CQ test",
            messageId: null,
            heardAt: "2026-12-07T12:00:03Z",
            path: "WIDE1-1*"));

        Assert.Same(sent, marked);
        Assert.True(sent.Digipeated);
    }

    [Fact]
    public void MarkDigipeatedFromOwnEcho_MarksSentAckTx_YellowOnly()
    {
        var messages = CreateService();
        // Auto-ACK TX: Body=ackNN, no MessageId — still Digipeated like normal Sent.
        var ackTx = AddSent(messages, "W1AW", "ack07", null, "2026-12-07T12:00:00Z");

        var marked = messages.MarkDigipeatedFromOwnEcho(OwnDigiEcho(
            to: "W1AW",
            body: "ACK07", // case-insensitive body match
            messageId: null,
            heardAt: "2026-12-07T12:00:04Z",
            path: "RS0ISS*"));

        Assert.Same(ackTx, marked);
        Assert.True(ackTx.Digipeated);

        // Even if Acknowledged were set somehow, Sent ACK rows stay yellow (no ack-of-ack).
        ackTx.Acknowledged = true;
        var row = TrafficListItemViewModel.FromMessage(ackTx);
        Assert.Equal("✓", row.AckMark);
        Assert.Equal("Digipeated", row.AckToolTip);
        Assert.Equal("digipeated", row.AckMarkKind);
    }

    [Fact]
    public void SentAckTx_AppearsInInboxPeerThread()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-ack-inbox-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            store.Save(new MessageStoreData
            {
                DigipeatedBackfillCompleted = true,
                HistoryLines =
                [
                    new HistoryLineEntry
                    {
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T11:00:00Z"),
                        Text = "seed",
                        Kind = HistoryLineKind.Normal
                    }
                ],
                Messages =
                [
                    new AprsMessage
                    {
                        FromCallsign = "W1AW",
                        ToCallsign = "N0CALL",
                        Body = "Hello",
                        MessageId = "07",
                        IsOutgoing = false,
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "W1AW",
                        Body = "ack07",
                        MessageId = null,
                        IsOutgoing = true,
                        Digipeated = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:01Z")
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            settings.Current.Aprs.ShowAckMessagesInTraffic = true; // opt-in to see ACK TX rows
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

            var inbox = vm.RootNodes.First(r => r.Title.StartsWith("Inbox", StringComparison.Ordinal));
            var peer = inbox.Children.Single(c => c.Callsign == "W1AW");
            vm.SelectedNode = peer;

            Assert.Contains(
                vm.TrafficListItems,
                r => r.IsOutgoingMessage &&
                     r.Body == "ack07" &&
                     r.AckMarkKind == "digipeated");
            Assert.Contains(vm.TrafficListItems, r => !r.IsOutgoingMessage && r.Body == "Hello");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void IngestOwnDigiEcho_MarksSent_DoesNotCreateInboxPeer()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-digi-inbox-" + Guid.NewGuid() + ".json");
        try
        {
            // Seed a restored store so demo traffic is not injected.
            var store = new MessageStoreService(path);
            store.Save(new MessageStoreData
            {
                HistoryLines =
                [
                    new HistoryLineEntry
                    {
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T11:00:00Z"),
                        Text = "seed",
                        Kind = HistoryLineKind.Normal
                    }
                ],
                Messages =
                [
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "KO6MBI",
                        Body = "Hello",
                        MessageId = "42",
                        IsOutgoing = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "KO6MBI",
                        ToCallsign = "N0CALL",
                        Body = "Hi",
                        MessageId = "01",
                        IsOutgoing = false,
                        HeardDirect = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T11:59:00Z")
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var tnc = new KissTncService(settings);
            var aprsIs = new AprsIsService(settings);
            var messages = new MessageService(settings, tnc, aprsIs, store);
            var sent = messages.Messages.Single(m => m.IsOutgoing);
            var vm = new MainViewModel(new AppServices(settings, tnc, aprsIs, messages));

            var inbox = vm.RootNodes.First(r => r.Title.StartsWith("Inbox", StringComparison.Ordinal));
            var inboxBefore = inbox.Children.Count;
            Assert.Contains(inbox.Children, c => c.Callsign == "KO6MBI");

            var echo = OwnDigiEcho(
                to: "KO6MBI",
                body: "Hello",
                messageId: "42",
                heardAt: "2026-12-07T12:00:05Z",
                path: "RS0ISS*");
            // Call mark + store directly (IngestRfMessage posts to Avalonia UI thread in headless tests).
            Assert.Same(sent, messages.MarkDigipeatedFromOwnEcho(echo));
            messages.Messages.Add(echo);
            UpsertTraffic(vm, echo);
            UpsertTraffic(vm, sent);

            Assert.True(sent.Digipeated);
            Assert.Equal(inboxBefore, inbox.Children.Count);

            // Digi echo must not appear as an Inbox conversation row under the peer.
            var peer = inbox.Children.Single(c => c.Callsign == "KO6MBI");
            vm.SelectedNode = peer;
            Assert.DoesNotContain(
                vm.TrafficListItems,
                r => !r.IsOutgoingMessage &&
                     string.Equals(r.From, "N0CALL", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(vm.TrafficListItems, r => r.IsOutgoingMessage && r.AckMarkKind == "digipeated");
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void TrafficListRow_YellowThenGreen_WhenDigipeatedThenAcked()
    {
        var digiOnly = TrafficListItemViewModel.FromMessage(new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "KO6MBI",
            Body = "Hi",
            MessageId = "90",
            IsOutgoing = true,
            Digipeated = true,
            Acknowledged = false,
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
        });
        Assert.Equal("✓", digiOnly.AckMark);
        Assert.Equal("Digipeated", digiOnly.AckToolTip);
        Assert.Equal("digipeated", digiOnly.AckMarkKind);
        Assert.NotNull(digiOnly.AckMarkForeground);

        var both = TrafficListItemViewModel.FromMessage(new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "KO6MBI",
            Body = "Hi",
            MessageId = "90",
            IsOutgoing = true,
            Digipeated = true,
            Acknowledged = true,
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
        });
        Assert.Equal("✓", both.AckMark);
        Assert.Equal("Acknowledged", both.AckToolTip);
        Assert.Equal("acknowledged", both.AckMarkKind);

        var pending = TrafficListItemViewModel.FromMessage(new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "KO6MBI",
            Body = "Hi",
            MessageId = "90",
            IsOutgoing = true,
            Digipeated = false,
            Acknowledged = false,
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
        });
        Assert.Equal("", pending.AckMark);
        Assert.Equal("", pending.AckMarkKind);
    }

    [Fact]
    public void Digipeated_PersistsAcrossReload()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-digi-persist-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            store.Save(new MessageStoreData
            {
                Messages =
                [
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "KO6MBI",
                        Body = "Hello",
                        MessageId = "90",
                        IsOutgoing = true,
                        Digipeated = true,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var messages = new MessageService(settings, new KissTncService(settings), new AprsIsService(settings), store);
            Assert.True(messages.Messages.Single().Digipeated);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void BackfillDigipeatedFlags_MarksSentFromStoredOwnEcho()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-digi-backfill-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            store.Save(new MessageStoreData
            {
                Messages =
                [
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "KO6MBI",
                        Body = "Hello",
                        MessageId = "90",
                        IsOutgoing = true,
                        Digipeated = false, // pre-feature Sent
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
                    },
                    // Own digi echo kept in MessageStore (not an Inbox row).
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "KO6MBI",
                        Body = "Hello",
                        MessageId = "90",
                        IsOutgoing = false,
                        HeardDirect = false,
                        DigipeaterPath = "RS0ISS*",
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:08Z")
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var messages = new MessageService(settings, new KissTncService(settings), new AprsIsService(settings), store);

            Assert.Equal(2, messages.Messages.Count);
            var sent = messages.Messages.Single(m => m.IsOutgoing);
            Assert.True(sent.Digipeated);

            // Backfill is written back so yellow ✓ survives later reloads without the echo.
            var reloaded = store.Load();
            Assert.NotNull(reloaded);
            Assert.True(reloaded!.DigipeatedBackfillCompleted);
            Assert.True(reloaded.Messages.Single(m => m.IsOutgoing).Digipeated);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void DigipeatedBackfill_RunsOnlyOnce_WhenStoreFlagSet()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-digi-once-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new MessageStoreService(path);
            store.Save(new MessageStoreData
            {
                DigipeatedBackfillCompleted = true, // already migrated
                Messages =
                [
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "KO6MBI",
                        Body = "Hello",
                        MessageId = "90",
                        IsOutgoing = true,
                        Digipeated = false,
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
                    },
                    new AprsMessage
                    {
                        FromCallsign = "N0CALL",
                        ToCallsign = "KO6MBI",
                        Body = "Hello",
                        MessageId = "90",
                        IsOutgoing = false,
                        HeardDirect = false,
                        DigipeaterPath = "RS0ISS*",
                        TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:08Z")
                    }
                ]
            });

            var settings = TestSettings.Create();
            settings.Current.Aprs.Callsign = "N0CALL";
            var messages = new MessageService(settings, new KissTncService(settings), new AprsIsService(settings), store);

            // Flag set → skip backfill; live MarkDigipeatedFromOwnEcho still available separately.
            Assert.False(messages.Messages.Single(m => m.IsOutgoing).Digipeated);
            Assert.True(store.Load().DigipeatedBackfillCompleted);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void BackfillDigipeatedFlags_DoesNotClearWhenEchoMissing()
    {
        var messages = CreateService();
        var sent = AddSent(messages, "KO6MBI", "Hello", "90", "2026-12-07T12:00:00Z");
        sent.Digipeated = true;

        Assert.Equal(0, messages.BackfillDigipeatedFlags());
        Assert.True(sent.Digipeated);
    }

    [Fact]
    public void OwnDigiEcho_IsRetentionUnprotected_ButKeptInStoreUntilTrim()
    {
        var messages = CreateService();
        var echo = OwnDigiEcho(
            to: "KO6MBI",
            body: "Hello",
            messageId: "90",
            heardAt: "2026-12-07T12:00:05Z",
            path: "RS0ISS*");
        Assert.False(messages.IsRetentionProtected(echo));
        Assert.True(messages.InvolvesOwnCallsign(echo));
    }

    private static void UpsertTraffic(MainViewModel vm, object item)
    {
        var method = typeof(MainViewModel).GetMethod(
            "UpsertTrafficItem",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(method);
        method.Invoke(vm, [item]);
    }

    private static MessageService CreateService()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        var store = new MessageStoreService(
            Path.Combine(Path.GetTempPath(), "cozmoaprs-digi-" + Guid.NewGuid() + ".json"));
        return new MessageService(settings, new KissTncService(settings), new AprsIsService(settings), store);
    }

    private static AprsMessage AddSent(
        MessageService messages,
        string to,
        string body,
        string? messageId,
        string sentAt)
    {
        var sent = new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = to,
            Body = body,
            MessageId = messageId,
            IsOutgoing = true,
            TimestampUtc = DateTimeOffset.Parse(sentAt)
        };
        messages.Messages.Add(sent);
        return sent;
    }

    private static AprsMessage OwnDigiEcho(
        string to,
        string body,
        string? messageId,
        string heardAt,
        string path) =>
        new()
        {
            FromCallsign = "N0CALL",
            ToCallsign = to,
            Body = body,
            MessageId = messageId,
            IsOutgoing = false,
            HeardDirect = false,
            DigipeaterPath = path,
            TimestampUtc = DateTimeOffset.Parse(heardAt)
        };
}
