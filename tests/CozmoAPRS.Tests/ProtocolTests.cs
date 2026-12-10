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

    [Fact]
    public void Kiss_EncodeWithTxDelay_PrependsTxDelayThenData()
    {
        var ax25 = new byte[] { 0x10, 0x20, 0x30 };
        var framed = KissFraming.EncodeWithTxDelay(ax25, txDelayUnits: 15, kissPort: 0);

        // TXDELAY: C0 01 0F C0  then DATA: C0 00 10 20 30 C0
        Assert.Equal(
            new byte[]
            {
                KissFraming.Fend, KissFraming.CmdTxDelay, 15, KissFraming.Fend,
                KissFraming.Fend, KissFraming.CmdData, 0x10, 0x20, 0x30, KissFraming.Fend
            },
            framed);
        Assert.Equal(30, KissFraming.DefaultTxDelayUnits); // RadioChat encodeTxStream default

        var deframer = new KissFraming.Deframer();
        var payloads = deframer.Push(framed).ToList();
        Assert.Equal(2, payloads.Count);
        Assert.Equal(new byte[] { 15 }, payloads[0]); // TXDELAY param (command byte stripped)
        Assert.Equal(ax25, payloads[1]);
    }

    [Fact]
    public void Ax25_EncodeUiFrame_OmitsFcs_ForKiss()
    {
        // KISS hosts send AX.25 without FCS; the TNC appends CRC-16-CCITT.
        var ax25 = Ax25Codec.EncodeUiFrame(
            Ax25Address.Parse("APRS"),
            Ax25Address.Parse("N0CALL"),
            Array.Empty<Ax25Address>(),
            "test"u8);
        Assert.True(Ax25Codec.TryDecode(ax25, out _));
        // UI + PID + "test" — no trailing 2-byte FCS.
        Assert.Equal(16 + 4, ax25.Length);
    }

    [Fact]
    public void Kiss_SplitFrames_SplitsTxDelayAndData()
    {
        var combined = KissFraming.EncodeWithTxDelay([0xAA, 0xBB], txDelayUnits: 15);
        var frames = KissFraming.SplitFrames(combined);
        Assert.Equal(2, frames.Count);
        Assert.Equal(
            new byte[] { KissFraming.Fend, KissFraming.CmdTxDelay, 15, KissFraming.Fend },
            frames[0]);
        Assert.Equal(
            new byte[] { KissFraming.Fend, KissFraming.CmdData, 0xAA, 0xBB, KissFraming.Fend },
            frames[1]);
    }

    [Fact]
    public void Benshi_RegisterNotification_IsHtStatusChanged()
    {
        var msg = BenshiCodec.BuildRegisterHtStatusChanged();
        Assert.Equal(5, msg.Length);
        Assert.Equal(0x00, msg[0]);
        Assert.Equal(BenshiCodec.GroupBasic, msg[1]);
        Assert.Equal(0x00, msg[2]);
        Assert.Equal(BenshiCodec.CmdRegisterNotification, msg[3]);
        Assert.Equal(BenshiCodec.EventHtStatusChanged, msg[4]);
    }

    [Fact]
    public void Benshi_EncodeDecode_RoundTripsAx25_AcrossFragments()
    {
        var ax25 = Enumerable.Range(0, 40).Select(i => (byte)i).ToArray();
        var codec = new BenshiCodec();
        // Force multiple HT_SEND_DATA messages (header 4 + flag 1 + payload).
        var msgs = codec.Encode(ax25, maxWriteBytes: 20);
        Assert.True(msgs.Count > 1);

        var rx = new BenshiCodec();
        var outFrames = new List<byte[]>();
        foreach (var msg in msgs)
        {
            // TX path uses CmdHtSendData; RX path uses EVENT_NOTIFICATION + DATA_RXD.
            // Build a synthetic indication that mirrors fragment flags/payload.
            Assert.Equal(BenshiCodec.GroupBasic, (msg[0] << 8) | msg[1]);
            var cmd = ((msg[2] << 8) | msg[3]) & 0x7FFF;
            Assert.Equal(BenshiCodec.CmdHtSendData, cmd);
            var body = msg.AsSpan(4);
            var indicate = BenshiCodec.BuildMessage(
                BenshiCodec.CmdEventNotification,
                [(byte)BenshiCodec.EventDataRxd, .. body.ToArray()]);
            outFrames.AddRange(rx.Decode(indicate));
        }

        Assert.Single(outFrames);
        Assert.Equal(ax25, outFrames[0]);
    }
}
