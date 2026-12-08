using System.Text;
using CozmoAPRS.Models;
using CozmoAPRS.Protocol;
using CozmoAPRS.Services;
using Xunit;

namespace CozmoAPRS.Tests;

public class MessageAckTests
{
    [Theory]
    [InlineData("ack01", true)]
    [InlineData("ACK99", true)]
    [InlineData("rejA1", true)]
    [InlineData("Rej12", true)]
    [InlineData("ack", false)]
    [InlineData("acknowledge", false)]
    [InlineData("Hello{01", false)]
    [InlineData("Hello", false)]
    [InlineData("", false)]
    public void IsAckOrRejectBody_DetectsAprsAckRej(string body, bool expected) =>
        Assert.Equal(expected, AprsCodec.IsAckOrRejectBody(body));

    [Fact]
    public void BuildMessageAckBody_UsesAckPlusId()
    {
        Assert.Equal("ack01", AprsCodec.BuildMessageAckBody("01"));
        Assert.Equal("ackAB12", AprsCodec.BuildMessageAckBody("ab12"));
        Assert.Equal(string.Empty, AprsCodec.BuildMessageAckBody(""));
    }

    [Fact]
    public void BuildMessageInfo_AckHasNoTrailingMessageId()
    {
        var info = Encoding.ASCII.GetString(AprsCodec.BuildMessageInfo("W1AW", "ack01", null));
        Assert.Equal(":W1AW     :ack01", info);
        Assert.DoesNotContain('{', info);
    }

    [Fact]
    public async Task TrySendMessageAck_SendsOnceForDirectInboxWithId()
    {
        var (messages, tnc, _) = CreateService(acksEnabled: true, tncConnected: true);
        var inbound = Inbox("W1AW", "N0CALL", "Hello ISS", "07");

        Assert.True(messages.IsEligibleForAutoAck(inbound));
        Assert.True(await messages.TrySendMessageAckAsync(inbound));
        Assert.Single(tnc.SentFrames);
        AssertAckFrame(tnc.SentFrames[0], from: "N0CALL", to: "W1AW", body: "ack07");

        // Digipeated duplicate — once only.
        Assert.False(await messages.TrySendMessageAckAsync(inbound));
        Assert.Single(tnc.SentFrames);
    }

    [Fact]
    public async Task TrySendMessageAck_NeverAcksReceivedAckOrRej()
    {
        var (messages, tnc, _) = CreateService(acksEnabled: true, tncConnected: true);

        var ackPkt = Inbox("W1AW", "N0CALL", "ack03", "99");
        Assert.False(messages.IsEligibleForAutoAck(ackPkt));
        Assert.False(await messages.TrySendMessageAckAsync(ackPkt));

        var rejPkt = Inbox("W1AW", "N0CALL", "rej03", "99");
        Assert.False(messages.IsEligibleForAutoAck(rejPkt));
        Assert.False(await messages.TrySendMessageAckAsync(rejPkt));

        Assert.Empty(tnc.SentFrames);
    }

    [Fact]
    public async Task TrySendMessageAck_RespectsEnableSettingAndTnc()
    {
        var (disabled, tncOffSetting, _) = CreateService(acksEnabled: false, tncConnected: true);
        var inbound = Inbox("W1AW", "N0CALL", "Ping", "02");
        Assert.True(disabled.IsEligibleForAutoAck(inbound));
        Assert.False(await disabled.TrySendMessageAckAsync(inbound));
        Assert.Empty(tncOffSetting.SentFrames);

        var (noTnc, tnc, _) = CreateService(acksEnabled: true, tncConnected: false);
        Assert.False(await noTnc.TrySendMessageAckAsync(inbound));
        Assert.Empty(tnc.SentFrames);
    }

    [Fact]
    public async Task TrySendMessageAck_SkipsMissingIdOrWrongAddressee()
    {
        var (messages, tnc, _) = CreateService(acksEnabled: true, tncConnected: true);

        Assert.False(await messages.TrySendMessageAckAsync(
            Inbox("W1AW", "N0CALL", "No id", messageId: null)));
        Assert.False(await messages.TrySendMessageAckAsync(
            Inbox("W1AW", "K9JKM", "Wrong to", "01")));
        Assert.Empty(tnc.SentFrames);
    }

    private static (MessageService Messages, RecordingKissTnc Tnc, string StorePath) CreateService(
        bool acksEnabled,
        bool tncConnected)
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-ack-" + Guid.NewGuid() + ".json");
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        settings.Current.Aprs.SendMessageAcknowledgements = acksEnabled;
        settings.Current.Aprs.SelectedPath = "ARISS,DP0SNX";
        var tnc = new RecordingKissTnc
        {
            State = tncConnected ? ConnectionState.Connected : ConnectionState.Disconnected
        };
        var aprsIs = new AprsIsService(settings);
        var store = new MessageStoreService(path);
        var messages = new MessageService(settings, tnc, aprsIs, store);
        return (messages, tnc, path);
    }

    private static AprsMessage Inbox(string from, string to, string body, string? messageId) =>
        new()
        {
            FromCallsign = from,
            ToCallsign = to,
            Body = body,
            MessageId = messageId,
            IsOutgoing = false,
            HeardDirect = true,
            TimestampUtc = DateTimeOffset.Parse("2026-12-07T12:00:00Z")
        };

    private static void AssertAckFrame(byte[] ax25, string from, string to, string body)
    {
        Assert.True(Ax25Codec.TryDecode(ax25, out var frame));
        Assert.NotNull(frame);
        Assert.Equal(from, frame!.Source.Display);
        var info = AprsCodec.Parse(frame.Information);
        Assert.Equal(AprsInfoKind.Message, info.Kind);
        Assert.Equal(to, info.MessageAddressee);
        Assert.Equal(body, info.MessageText);
        Assert.True(string.IsNullOrEmpty(info.MessageId));
    }

    private sealed class RecordingKissTnc : IKissTncService
    {
        public List<byte[]> SentFrames { get; } = [];
        public ConnectionState State { get; set; } = ConnectionState.Disconnected;
        public string StatusText => State.ToString();
        public bool IsEnabled { get; private set; } = true;

        public event EventHandler? StateChanged;
#pragma warning disable CS0067 // Required by IKissTncService; unused in recording stub.
        public event EventHandler<byte[]>? FrameReceived;
        public event EventHandler<string>? ConnectionFailed;
#pragma warning restore CS0067

        public void BeginConnecting() => State = ConnectionState.Connecting;

        public Task ConnectAsync(CancellationToken cancellationToken = default)
        {
            State = ConnectionState.Connected;
            StateChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public Task DisconnectAsync()
        {
            State = ConnectionState.Disconnected;
            StateChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public Task SendFrameAsync(ReadOnlyMemory<byte> ax25Frame, CancellationToken cancellationToken = default)
        {
            if (State != ConnectionState.Connected)
                throw new InvalidOperationException("TNC is not connected.");
            SentFrames.Add(ax25Frame.ToArray());
            return Task.CompletedTask;
        }

        public void SetEnabled(bool enabled) => IsEnabled = enabled;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
