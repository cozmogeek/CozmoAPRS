using System.Text;
using CozmoAPRS.Models;
using CozmoAPRS.Protocol;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class AckListRowBodyTests
{
    [Theory]
    [InlineData("ack95\r", "ack95")]
    [InlineData("ack95\r\n", "ack95")]
    [InlineData("ack95\n", "ack95")]
    [InlineData("Hello\r\nthere", "Hellothere")]
    public void NormalizeListBody_StripsCrLf(string raw, string expected) =>
        Assert.Equal(expected, TrafficListItemViewModel.NormalizeListBody(raw));

    [Fact]
    public void Parse_AckWithTrailingCr_HasSingleLineBody()
    {
        var info = AprsCodec.Parse(":W1AW     :ack95\r");
        Assert.Equal(AprsInfoKind.Message, info.Kind);
        Assert.Equal("ack95", info.MessageText);
        Assert.DoesNotContain('\r', info.MessageText!);
        Assert.DoesNotContain('\n', info.MessageText!);
    }

    [Fact]
    public void FromMessage_AckRowBody_MatchesNormalMessageHeightText()
    {
        var ack = new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "W1AW",
            Body = "ack95\r\n",
            IsOutgoing = true,
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
        };
        var row = TrafficListItemViewModel.FromMessage(ack);
        Assert.Equal("ack95", row.Body);
        Assert.DoesNotContain('\r', row.Body);
        Assert.DoesNotContain('\n', row.Body);
    }

    [Fact]
    public void ToMessage_SanitizesInfoCr()
    {
        var infoBytes = Encoding.ASCII.GetBytes(":N0CALL   :ack01\r");
        var ax25 = Ax25Codec.EncodeUiFrame(
            Ax25Address.Parse("APRS"),
            Ax25Address.Parse("W1AW"),
            Array.Empty<Ax25Address>(),
            infoBytes);
        Assert.True(Ax25Codec.TryDecode(ax25, out var frame));
        var parsed = AprsCodec.Parse(frame!.Information);
        var msg = AprsCodec.ToMessage(frame, parsed);
        Assert.NotNull(msg);
        Assert.Equal("ack01", msg!.Body);
    }
}
