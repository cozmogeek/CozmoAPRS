using CozmoAPRS.Models;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class DirectInboxBeepTests
{
    [Fact]
    public void IsOutgoingMessage_AndBeacons_AreNotDirectInboxCandidates()
    {
        // Gating mirrors MainViewModel.IsDirectInboxMessage: to-me, not outgoing, not from-me.
        var toMe = new AprsMessage
        {
            FromCallsign = "W1AW",
            ToCallsign = "N0CALL",
            Body = "Hi",
            IsOutgoing = false
        };
        var outbox = new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "W1AW",
            Body = "Sent",
            IsOutgoing = true
        };
        var overheard = new AprsMessage
        {
            FromCallsign = "K9JKM",
            ToCallsign = "KO6MBI",
            Body = "599",
            IsOutgoing = false
        };

        Assert.True(IsDirect(toMe, "N0CALL"));
        Assert.False(IsDirect(outbox, "N0CALL"));
        Assert.False(IsDirect(overheard, "N0CALL"));
        Assert.False(TrafficListItemViewModel.FromBeacon(new AprsBeacon
        {
            Callsign = "RS0ISS",
            Comment = "ARISS",
            TimestampUtc = DateTimeOffset.UtcNow
        }).IsOutgoingMessage);
    }

    [Fact]
    public void IncomingCq_IsBeepCandidate_LikeInbox()
    {
        // MainViewModel beeps for inbound To=CQ (not own TX / not from-me echo).
        var inboundCq = new AprsMessage
        {
            FromCallsign = "W1AW",
            ToCallsign = "CQ",
            Body = "Hello CQ @ FN31",
            IsOutgoing = false
        };
        var ownCq = new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "CQ",
            Body = "Listening @ CN87",
            IsOutgoing = true
        };
        var ownCqEcho = new AprsMessage
        {
            FromCallsign = "N0CALL",
            ToCallsign = "CQ",
            Body = "Listening @ CN87",
            IsOutgoing = false
        };

        Assert.True(MainViewModel.IsCqMessage(inboundCq));
        Assert.True(ShouldBeepCq(inboundCq, "N0CALL"));
        Assert.False(ShouldBeepCq(ownCq, "N0CALL"));
        Assert.False(ShouldBeepCq(ownCqEcho, "N0CALL"));
    }

    private static bool ShouldBeepCq(AprsMessage m, string myCall) =>
        MainViewModel.IsCqMessage(m) &&
        !m.IsOutgoing &&
        !string.Equals(m.FromCallsign, myCall, StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void BeepWav_IsPresentOnDiskAsAvaloniaAsset()
    {
        var repoWav = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "CozmoAPRS", "Assets", "beep.wav"));
        // Prefer source tree path when tests run from bin/
        if (!File.Exists(repoWav))
        {
            repoWav = Path.GetFullPath(Path.Combine(
                Directory.GetCurrentDirectory(),
                "src", "CozmoAPRS", "Assets", "beep.wav"));
        }

        Assert.True(File.Exists(repoWav), $"Expected Assets/beep.wav at {repoWav}");
        var bytes = File.ReadAllBytes(repoWav);
        Assert.True(bytes.Length > 12);
        Assert.Equal((byte)'R', bytes[0]);
        Assert.Equal((byte)'I', bytes[1]);
        Assert.Equal((byte)'F', bytes[2]);
        Assert.Equal((byte)'F', bytes[3]);
    }

    private static bool IsDirect(AprsMessage m, string myCall) =>
        !string.IsNullOrEmpty(myCall) &&
        !m.IsOutgoing &&
        !string.Equals(m.FromCallsign, myCall, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(m.ToCallsign, myCall, StringComparison.OrdinalIgnoreCase);
}
