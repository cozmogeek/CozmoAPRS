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
        "Direct Inbox and Outbox / Sent messages are never removed by cleanup.";

    public CleanupViewModel(MessageService messages)
    {
        _messages = messages;
    }

    [RelayCommand]
    private void DeleteNonIgated()
    {
        var n = _messages.CleanupNonIgatedMessages();
        Status = n == 0
            ? "No non-igated overheard messages to remove."
            : $"Removed {n} non-igated message(s).";
    }

    [RelayCommand]
    private void DeleteNotDirectlyHeard()
    {
        var n = _messages.CleanupNotDirectlyHeardMessages();
        Status = n == 0
            ? "No digipeated-only overheard messages to remove."
            : $"Removed {n} message(s) not heard direct.";
    }

    [RelayCommand]
    private async Task DeleteAllAsync(Window? owner)
    {
        if (owner is not null)
        {
            var confirm = new ConfirmDialogWindow(
                "Delete all overheard messages?",
                "This removes every message except Direct Inbox and Outbox / Sent. This cannot be undone.");
            var accepted = await confirm.ShowDialog<bool>(owner);
            if (!accepted)
                return;
        }

        var n = _messages.CleanupAllUnprotectedMessages();
        Status = n == 0
            ? "No overheard messages to remove."
            : $"Removed {n} overheard message(s).";
    }
}
