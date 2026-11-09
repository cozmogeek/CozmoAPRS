using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CozmoAPRS.Services;
using CozmoAPRS.Views;

namespace CozmoAPRS.ViewModels;

public partial class CleanupViewModel : ViewModelBase
{
    private readonly MessageService _messages;

    [ObservableProperty]
    private string _status =
        "Direct Inbox, Outbox / Sent, and your own TX beacons are never removed by cleanup.";

    public CleanupViewModel(MessageService messages)
    {
        _messages = messages;
    }

    [RelayCommand]
    private void DeleteNonIgated()
    {
        var n = _messages.CleanupNonIgatedMessages();
        Status = n == 0
            ? "No non-igated overheard traffic to remove."
            : $"Removed {n} non-igated item(s).";
    }

    [RelayCommand]
    private void DeleteNotDirectlyHeard()
    {
        var n = _messages.CleanupNotDirectlyHeardMessages();
        Status = n == 0
            ? "No digipeated-only overheard traffic to remove."
            : $"Removed {n} item(s) not heard direct.";
    }

    [RelayCommand]
    private async Task DeleteAllAsync(Window? owner)
    {
        if (owner is not null)
        {
            var confirm = new ConfirmDialogWindow(
                "Delete all overheard traffic?",
                "This removes overheard messages and beacons. Direct Inbox, Outbox / Sent, and your own TX beacons are kept. This cannot be undone.");
            var accepted = await confirm.ShowDialog<bool>(owner);
            if (!accepted)
                return;
        }

        var n = _messages.CleanupAllUnprotectedMessages();
        Status = n == 0
            ? "No overheard traffic to remove."
            : $"Removed {n} overheard item(s).";
    }
}
