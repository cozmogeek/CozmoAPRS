using System.Collections.ObjectModel;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CozmoAPRS.Services;
using CozmoAPRS.Views;

namespace CozmoAPRS.ViewModels;

public sealed record BeaconAgeChoice(int Days)
{
    public string Label => Days == 1 ? "1 day" : $"{Days} days";
    public override string ToString() => Label;
}

public partial class CleanupViewModel : ViewModelBase
{
    private readonly MessageService _messages;

    /// <summary>Beacon age presets for age-based cleanup — not persisted.</summary>
    public ObservableCollection<BeaconAgeChoice> BeaconAgeChoices { get; } = new(
    [
        new(1), new(2), new(5), new(7), new(14), new(30)
    ]);

    [ObservableProperty]
    private BeaconAgeChoice _selectedBeaconAge;

    [ObservableProperty]
    private string _status =
        "Choose a cleanup action. Age choice is not saved between sessions.";

    public CleanupViewModel(MessageService messages)
    {
        _messages = messages;
        _selectedBeaconAge = BeaconAgeChoices.First(c => c.Days == 7);
    }

    [RelayCommand]
    private async Task DeleteAllBeaconsAsync(Window? owner)
    {
        if (owner is not null)
        {
            var confirm = new ConfirmDialogWindow(
                "Delete all beacons?",
                "This removes every beacon from the tree, including your own TX beacons. Messages are not affected. This cannot be undone.");
            var accepted = await confirm.ShowDialog<bool>(owner);
            if (!accepted)
                return;
        }

        var n = _messages.CleanupAllBeacons();
        Status = n == 0
            ? "No beacons to remove."
            : $"Removed {n} beacon(s).";
    }

    [RelayCommand]
    private void DeleteMessagesNotInvolvingSelf()
    {
        var n = _messages.CleanupMessagesNotInvolvingSelf();
        Status = n == 0
            ? "No overheard messages to remove (to/from your callsign are kept)."
            : $"Removed {n} message(s) not to or from your callsign.";
    }

    [RelayCommand]
    private void DeleteOldBeacons()
    {
        var days = SelectedBeaconAge?.Days ?? 7;
        if (days < 1)
            days = 1;

        var n = _messages.CleanupBeaconsOlderThan(TimeSpan.FromDays(days));
        Status = n == 0
            ? $"No beacons older than {days} day(s)."
            : $"Removed {n} beacon(s) older than {days} day(s).";
    }
}
