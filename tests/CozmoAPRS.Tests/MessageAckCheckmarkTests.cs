using CozmoAPRS.Models;
using CozmoAPRS.Protocol;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class MessageAckCheckmarkTests
{
    [Theory]
    [InlineData("ack95", "95")]
    [InlineData("ACK01", "01")]
    [InlineData("ackAB", "AB")]
    public void TryGetAckedMessageId_ParsesAck(string body, string expectedId)
    {
        Assert.True(AprsCodec.TryGetAckedMessageId(body, out var id));
        Assert.Equal(expectedId, id);
    }

    [Theory]
    [InlineData("rej95")]
    [InlineData("Hello")]
    [InlineData("ack")]
    public void TryGetAckedMessageId_RejectsNonAck(string body) =>
        Assert.False(AprsCodec.TryGetAckedMessageId(body, out _));

    [Fact]
    public void MarkAcknowledgedFromIncomingAck_MatchesOutgoingByIdAndPeer()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        var tnc = new KissTncService(settings);
        var aprsIs = new AprsIsService(settings);
        var store = new MessageStoreService(
            Path.Combine(Path.GetTempPath(), "cozmoaprs-ack-mark-" + Guid.NewGuid() + ".json"));
        var messages = new MessageService(settings, tnc, aprsIs, store);

        var sent = new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "W1AW",
            Body = "Hello",
            MessageId = "95",
            IsOutgoing = true,
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
        };
        messages.Messages.Add(sent);

        var ack = new AprsMessage
        {
            FromCallsign = "W1AW",
            ToCallsign = "N0CALL",
            Body = "ack95",
            IsOutgoing = false,
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:05Z")
        };

        var marked = messages.MarkAcknowledgedFromIncomingAck(ack);
        Assert.Same(sent, marked);
        Assert.True(sent.Acknowledged);

        // Already acknowledged — no second hit.
        Assert.Null(messages.MarkAcknowledgedFromIncomingAck(ack));
    }

    [Fact]
    public void MarkAcknowledgedFromIncomingAck_IgnoresWrongPeerOrRej()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        var tnc = new KissTncService(settings);
        var aprsIs = new AprsIsService(settings);
        var store = new MessageStoreService(
            Path.Combine(Path.GetTempPath(), "cozmoaprs-ack-mark2-" + Guid.NewGuid() + ".json"));
        var messages = new MessageService(settings, tnc, aprsIs, store);

        var sent = new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "W1AW",
            Body = "Hello",
            MessageId = "01",
            IsOutgoing = true,
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
        };
        messages.Messages.Add(sent);

        Assert.Null(messages.MarkAcknowledgedFromIncomingAck(new AprsMessage
        {
            FromCallsign = "K9JKM",
            ToCallsign = "N0CALL",
            Body = "ack01",
            IsOutgoing = false
        }));
        Assert.False(sent.Acknowledged);

        Assert.Null(messages.MarkAcknowledgedFromIncomingAck(new AprsMessage
        {
            FromCallsign = "W1AW",
            ToCallsign = "N0CALL",
            Body = "rej01",
            IsOutgoing = false
        }));
        Assert.False(sent.Acknowledged);
    }

    [Fact]
    public void TrafficListRow_ShowsCheckmarkAndAcknowledgedTooltip()
    {
        var row = TrafficListItemViewModel.FromMessage(new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "W1AW",
            Body = "Hi",
            MessageId = "95",
            IsOutgoing = true,
            Acknowledged = true,
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
        });
        Assert.Equal("✓", row.AckMark);
        Assert.Equal("Acknowledged", row.AckToolTip);

        var pending = TrafficListItemViewModel.FromMessage(new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "W1AW",
            Body = "Hi",
            MessageId = "95",
            IsOutgoing = true,
            Acknowledged = false,
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
        });
        Assert.Equal("", pending.AckMark);
        Assert.Null(pending.AckToolTip);
    }
}
