using System.Text;
using CozmoAPRS.Protocol;
using Xunit;

namespace CozmoAPRS.Tests;

public class ProtocolTests
{
    [Fact]
    public void Ax25_Message_RoundTrips_Through_Kiss()
    {
        var info = AprsCodec.BuildMessageInfo("W1AW", "Hello via ISS", "01");
        var ax25 = Ax25Codec.EncodeUiFrame(
            Ax25Address.Parse("APRS"),
            Ax25Address.Parse("N0CALL-7"),
            Ax25Codec.ParsePath("ARISS,DP0SNX"),
            info);

        var kiss = KissFraming.Encode(ax25, kissPort: 0);
        var deframer = new KissFraming.Deframer();
        var payloads = deframer.Push(kiss).ToList();
        Assert.Single(payloads);

        Assert.True(Ax25Codec.TryDecode(payloads[0], out var frame));
        Assert.NotNull(frame);
        Assert.Equal("N0CALL-7", frame!.Source.Display);
        Assert.Equal("APRS", frame.Destination.Display);
        Assert.Equal(2, frame.Digipeaters.Count);
        Assert.Equal("ARISS", frame.Digipeaters[0].Display);
        Assert.Equal("DP0SNX", frame.Digipeaters[1].Display);

        var parsed = AprsCodec.Parse(frame.Information);
        Assert.Equal(AprsInfoKind.Message, parsed.Kind);
        Assert.Equal("W1AW", parsed.MessageAddressee);
        Assert.Equal("Hello via ISS", parsed.MessageText);
        Assert.Equal("01", parsed.MessageId);

        var msg = AprsCodec.ToMessage(frame, parsed);
        Assert.NotNull(msg);
        Assert.False(msg!.HeardDirect); // digipeater path present
        Assert.False(string.IsNullOrWhiteSpace(msg.DigipeaterPath));

        var tnc2 = frame.ToTnc2();
        Assert.StartsWith("N0CALL-7>APRS,ARISS,DP0SNX:", tnc2);
        Assert.Contains(":W1AW     :Hello via ISS{01", tnc2);
    }

    [Fact]
    public void DirectPath_EmptyDigipeaters_MarksHeardDirect()
    {
        var info = AprsCodec.BuildMessageInfo("N0CALL", "Direct RF", "03");
        var ax25 = Ax25Codec.EncodeUiFrame(
            Ax25Address.Parse("APRS"),
            Ax25Address.Parse("W1AW"),
            Array.Empty<Ax25Address>(),
            info);

        Assert.True(Ax25Codec.TryDecode(ax25, out var frame));
        var parsed = AprsCodec.Parse(frame!.Information);
        var msg = AprsCodec.ToMessage(frame, parsed);
        Assert.NotNull(msg);
        Assert.True(msg!.HeardDirect);
        Assert.True(string.IsNullOrWhiteSpace(msg.DigipeaterPath));
        Assert.True(AprsCodec.IsDirectPath(null));
        Assert.True(AprsCodec.IsDirectPath(""));
        Assert.False(AprsCodec.IsDirectPath("WIDE1-1"));
    }

    [Fact]
    public void Ax25_Beacon_RoundTrips()
    {
        var info = AprsCodec.BuildPositionInfo("4903.50N/07201.75W-", "CozmoAPRS");
        var ax25 = Ax25Codec.EncodeUiFrame(
            Ax25Address.Parse("APRS"),
            Ax25Address.Parse("N0CALL"),
            Ax25Codec.ParsePath("WIDE1-1"),
            info);

        Assert.True(Ax25Codec.TryDecode(ax25, out var frame));
        var parsed = AprsCodec.Parse(frame!.Information);
        Assert.Equal(AprsInfoKind.PositionOrBeacon, parsed.Kind);
        Assert.Contains("CozmoAPRS", parsed.RawText);
    }

    [Fact]
    public void Kiss_Escapes_Fend_And_Fesc()
    {
        var payload = new byte[] { 0x01, KissFraming.Fend, 0x02, KissFraming.Fesc, 0x03 };
        var encoded = KissFraming.Encode(payload);
        var decoded = new KissFraming.Deframer().Push(encoded).Single();
        Assert.Equal(payload, decoded);
    }
}
