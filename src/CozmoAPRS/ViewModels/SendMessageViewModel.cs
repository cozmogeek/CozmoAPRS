using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CozmoAPRS.Protocol;
using CozmoAPRS.Services;

namespace CozmoAPRS.ViewModels;

public partial class SendMessageViewModel : ViewModelBase
{
    private readonly SettingsService _settings;
    private readonly MessageService _messages;

    [ObservableProperty]
    private string _toCallsign = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CharactersRemaining))]
    [NotifyPropertyChangedFor(nameof(CharactersRemainingHint))]
    private string _body = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MessageIdHint))]
    private string _messageId = string.Empty;

    [ObservableProperty]
    private string? _error;

    /// <summary>True after a successful send — MessageId is the assigned id.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MessageIdHint))]
    private bool _sent;

    public ObservableCollection<string> RecentCallsigns { get; } = [];

    public int CharactersRemaining =>
        Math.Max(0, AprsCodec.MessageTextMaxLength - (Body?.Length ?? 0));

    public string CharactersRemainingHint =>
        $"{CharactersRemaining} character{(CharactersRemaining == 1 ? "" : "s")} remaining";

    /// <summary>
    /// Message ID digits/letters only (the <c>{</c> on the wire is the delimiter, not part of the ID).
    /// </summary>
    public string MessageIdHint =>
        Sent
            ? $"Sent with ID {MessageId} (for ACK)"
            : $"Outgoing ID {MessageId} (for ACK)";

    public SendMessageViewModel(
        SettingsService settings,
        MessageService messages,
        string? prefillTo = null,
        string? prefillBody = null)
    {
        _settings = settings;
        _messages = messages;
        MessageId = _messages.PeekNextMessageId();
        foreach (var c in settings.Current.RecentCallsigns)
            RecentCallsigns.Add(c);
        if (!string.IsNullOrWhiteSpace(prefillTo))
            ToCallsign = prefillTo.Trim().ToUpperInvariant();
        if (!string.IsNullOrWhiteSpace(prefillBody))
            Body = AprsCodec.SanitizeMessageText(prefillBody);
    }

    partial void OnBodyChanged(string value)
    {
        if (value.Length <= AprsCodec.MessageTextMaxLength)
            return;
        Body = value[..AprsCodec.MessageTextMaxLength];
    }

    public async Task<bool> SendAsync()
    {
        Error = null;
        if (!_settings.Current.Aprs.CanTransmit)
        {
            Error = "Set your callsign in APRS Config before transmitting.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(ToCallsign))
        {
            Error = "To callsign is required.";
            return false;
        }

        Body = AprsCodec.SanitizeMessageText(Body);
        if (string.IsNullOrWhiteSpace(Body))
        {
            Error = "Message body is required.";
            return false;
        }

        try
        {
            var assignedId = await _messages.SendMessageAsync(ToCallsign, Body);
            MessageId = assignedId;
            Sent = true;
            return true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            return false;
        }
    }
}
