using CozmoAPRS.Protocol;
using Xunit;

namespace CozmoAPRS.Tests;

public class HistoryCallsignTests
{
    private const string MsgLine =
        "2026-11-05 12:00:00Z  RX  W1AW > N0CALL-7: Hello there";

    [Fact]
    public void TryGetAt_FromCallsign()
    {
        var idx = MsgLine.IndexOf("W1AW", StringComparison.Ordinal) + 2;
        Assert.True(HistoryCallsign.TryGetAt(MsgLine, idx, out var call));
        Assert.Equal("W1AW", call);
    }

    [Fact]
    public void TryGetAt_ToCallsignWithSsid()
    {
        var idx = MsgLine.IndexOf("N0CALL-7", StringComparison.Ordinal) + 5;
        Assert.True(HistoryCallsign.TryGetAt(MsgLine, idx, out var call));
        Assert.Equal("N0CALL-7", call);
    }

    [Fact]
    public void TryGetAt_RejectsRxKeyword()
    {
        var idx = MsgLine.IndexOf(" RX ", StringComparison.Ordinal) + 2;
        Assert.False(HistoryCallsign.TryGetAt(MsgLine, idx, out _));
    }

    [Fact]
    public void TryGetAt_RejectsTimestampFragment()
    {
        var idx = MsgLine.IndexOf("12:00", StringComparison.Ordinal);
        Assert.False(HistoryCallsign.TryGetAt(MsgLine, idx, out _));
    }

    [Fact]
    public void TryGetAt_BeaconLine()
    {
        const string beacon = "2026-11-05 04:02:00Z  BEACON  RS0ISS: ARISS @ 2026-11-05 04:02:00Z";
        var idx = beacon.IndexOf("RS0ISS", StringComparison.Ordinal);
        Assert.True(HistoryCallsign.TryGetAt(beacon, idx, out var call));
        Assert.Equal("RS0ISS", call);
    }

    [Fact]
    public void TryGetAt_StripsDigipeatStar()
    {
        const string line = "2026-11-05 12:00:00Z  RX  WIDE2-1* > N0CALL: x";
        // WIDE2-1 is a path alias — still callsign-shaped; Brandon asked for clicked token.
        var idx = line.IndexOf("WIDE2-1*", StringComparison.Ordinal);
        Assert.True(HistoryCallsign.TryGetAt(line, idx, out var call));
        Assert.Equal("WIDE2-1", call);
    }

    [Fact]
    public void BuildAprsFiRawUrl_EncodesCall()
    {
        Assert.Equal(
            "https://aprs.fi/?c=raw&call=N0CALL-7",
            HistoryCallsign.BuildAprsFiRawUrl("n0call-7"));
    }
}
