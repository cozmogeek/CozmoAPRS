using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CozmoAPRS.Models.Settings;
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

    /// <summary>Configured Maidenhead gridsquare for the insert button label (empty when unset).</summary>
    public string GridSquareButtonLabel { get; }

    /// <summary>True when a valid gridsquare is configured and can be inserted.</summary>
    public bool CanInsertGridSquare { get; }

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
            ToCallsign = AprsCodec.ClampAddresseeInput(prefillTo);
        if (!string.IsNullOrWhiteSpace(prefillBody))
            Body = AprsCodec.SanitizeMessageText(prefillBody);

        var grid = AprsSettings.NormalizeGridsquare(settings.Current.Aprs.Gridsquare);
        CanInsertGridSquare = !string.IsNullOrWhiteSpace(grid) && AprsSettings.IsValidGridsquare(grid);
        GridSquareButtonLabel = CanInsertGridSquare ? grid : "Grid";
    }

    partial void OnToCallsignChanged(string value)
    {
        var clamped = AprsCodec.ClampAddresseeInput(value);
        if (string.Equals(value, clamped, StringComparison.Ordinal))
            return;
        ToCallsign = clamped;
    }

    partial void OnBodyChanged(string value)
    {
        if (value.Length <= AprsCodec.MessageTextMaxLength)
            return;
        Body = value[..AprsCodec.MessageTextMaxLength];
    }

    /// <summary>
    /// Insert <paramref name="snippet"/> into <paramref name="text"/> at <paramref name="caret"/>,
    /// adding a leading/trailing space only when the adjacent character is non-whitespace.
    /// Truncates to the APRS message max length. Returns the new caret after the snippet (+ trail space).
    /// </summary>
    public static string InsertSnippetAtCaret(
        string? text,
        int caret,
        string snippet,
        out int newCaret)
    {
        text ??= string.Empty;
        snippet = (snippet ?? string.Empty).Trim();
        if (snippet.Length == 0)
        {
            newCaret = Math.Clamp(caret, 0, text.Length);
            return text;
        }

        caret = Math.Clamp(caret, 0, text.Length);
        var needLead = caret > 0 && !char.IsWhiteSpace(text[caret - 1]);
        var needTrail = caret < text.Length && !char.IsWhiteSpace(text[caret]);
        var insert = (needLead ? " " : "") + snippet + (needTrail ? " " : "");

        var next = text.Insert(caret, insert);
        if (next.Length > AprsCodec.MessageTextMaxLength)
            next = next[..AprsCodec.MessageTextMaxLength];

        newCaret = Math.Min(caret + insert.Length, next.Length);
        return AprsCodec.SanitizeMessageText(next);
    }

    /// <summary>Insert a quick-text snippet into Body at the given caret; returns the new caret index.</summary>
    public int InsertAtCaret(int caret, string snippet)
    {
        Body = InsertSnippetAtCaret(Body, caret, snippet, out var newCaret);
        return newCaret;
    }

    public async Task<bool> SendAsync()
    {
        Error = null;
        if (!_settings.Current.Aprs.CanTransmit)
        {
            Error = "Set your callsign in APRS Config before transmitting.";
            return false;
        }

        ToCallsign = AprsCodec.ClampAddresseeInput(ToCallsign);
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
