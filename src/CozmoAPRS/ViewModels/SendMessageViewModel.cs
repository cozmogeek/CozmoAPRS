using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CozmoAPRS.Services;

namespace CozmoAPRS.ViewModels;

public partial class SendMessageViewModel : ViewModelBase
{
    private readonly SettingsService _settings;
    private readonly MessageService _messages;

    [ObservableProperty]
    private string _toCallsign = string.Empty;

    [ObservableProperty]
    private string _body = string.Empty;

    [ObservableProperty]
    private string? _error;

    public ObservableCollection<string> RecentCallsigns { get; } = [];

    public SendMessageViewModel(SettingsService settings, MessageService messages, string? prefillTo = null)
    {
        _settings = settings;
        _messages = messages;
        foreach (var c in settings.Current.RecentCallsigns)
            RecentCallsigns.Add(c);
        if (!string.IsNullOrWhiteSpace(prefillTo))
            ToCallsign = prefillTo.Trim().ToUpperInvariant();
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

        if (string.IsNullOrWhiteSpace(Body))
        {
            Error = "Message body is required.";
            return false;
        }

        try
        {
            await _messages.SendMessageAsync(ToCallsign, Body);
            return true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            return false;
        }
    }
}
