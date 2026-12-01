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

    /// <summary>Digipeater callsigns found in current stored traffic paths.</summary>
    public ObservableCollection<string> DigipeaterChoices { get; } = [];

    [ObservableProperty]
    private BeaconAgeChoice _selectedBeaconAge;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteByDigipeaterCommand))]
    private string? _selectedDigipeater;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoDigipeaterChoices))]
    private bool _hasDigipeaterChoices;

    public bool NoDigipeaterChoices => !HasDigipeaterChoices;

    [ObservableProperty]
    private string _status =
        "Choose a cleanup action. Age / digipeater choices are not saved between sessions.";

    public CleanupViewModel(MessageService messages)
    {
        _messages = messages;
        _selectedBeaconAge = BeaconAgeChoices.First(c => c.Days == 7);
        RefreshDigipeaterChoices();
    }

    public void RefreshDigipeaterChoices()
    {
        var previous = SelectedDigipeater;
        DigipeaterChoices.Clear();
        foreach (var digi in _messages.ListDigipeaterPathsInStore())
            DigipeaterChoices.Add(digi);

        HasDigipeaterChoices = DigipeaterChoices.Count > 0;
        if (previous is not null &&
            DigipeaterChoices.Contains(previous, StringComparer.OrdinalIgnoreCase))
        {
            SelectedDigipeater = DigipeaterChoices.First(d =>
                string.Equals(d, previous, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            SelectedDigipeater = HasDigipeaterChoices ? DigipeaterChoices[0] : null;
        }

        DeleteByDigipeaterCommand.NotifyCanExecuteChanged();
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
        RefreshDigipeaterChoices();
    }

    [RelayCommand]
    private void DeleteMessagesNotInvolvingSelf()
    {
        var n = _messages.CleanupMessagesNotInvolvingSelf();
        Status = n == 0
            ? "No overheard messages to remove (to/from your callsign are kept)."
            : $"Removed {n} message(s) not to or from your callsign.";
        RefreshDigipeaterChoices();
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
        RefreshDigipeaterChoices();
    }

    private bool CanDeleteByDigipeater() =>
        HasDigipeaterChoices && !string.IsNullOrWhiteSpace(SelectedDigipeater);

    [RelayCommand(CanExecute = nameof(CanDeleteByDigipeater))]
    private async Task DeleteByDigipeaterAsync(Window? owner)
    {
        var digi = SelectedDigipeater?.Trim();
        if (string.IsNullOrWhiteSpace(digi))
            return;

        if (owner is not null)
        {
            var confirm = new ConfirmDialogWindow(
                $"Delete traffic via {digi}?",
                $"This removes messages and beacons whose digipeater path includes {digi}. This cannot be undone.");
            var accepted = await confirm.ShowDialog<bool>(owner);
            if (!accepted)
                return;
        }

        var n = _messages.CleanupByDigipeater(digi);
        Status = n == 0
            ? $"No messages or beacons used digipeater {digi}."
            : $"Removed {n} item(s) via {digi}.";
        RefreshDigipeaterChoices();
    }
}
