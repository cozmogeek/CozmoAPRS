using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;
using CozmoAPRS.Services;

namespace CozmoAPRS.ViewModels;

public partial class AprsConfigViewModel : ViewModelBase
{
    private readonly SettingsService _settings;

    [ObservableProperty]
    private string _callsign = string.Empty;

    [ObservableProperty]
    private string _location = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BeaconCommentLengthHint))]
    private string _beaconComment = "CozmoAPRS";

    [ObservableProperty]
    private string _pathInput = "ARISS,DP0SNX";

    [ObservableProperty]
    private string? _selectedSavedPath;

    [ObservableProperty]
    private bool _sendMessageAcknowledgements = true;

    [ObservableProperty]
    private int _retryCount = 3;

    [ObservableProperty]
    private int _retryDelaySeconds = 15;

    [ObservableProperty]
    private string? _validationError;

    public ObservableCollection<string> SavedPaths { get; } = [];

    public string BeaconCommentLengthHint =>
        $"{BeaconComment?.Length ?? 0}/{AprsCodec.CommentMaxLength} characters (APRS max)";

    public AprsConfigViewModel(SettingsService settings)
    {
        _settings = settings;
        LoadFrom(settings.Current.Aprs);
    }

    private void LoadFrom(AprsSettings aprs)
    {
        Callsign = aprs.Callsign;
        Location = aprs.Location;
        BeaconComment = string.IsNullOrWhiteSpace(aprs.BeaconComment)
            ? "CozmoAPRS"
            : AprsCodec.SanitizeComment(aprs.BeaconComment);
        PathInput = aprs.SelectedPath;
        SendMessageAcknowledgements = aprs.SendMessageAcknowledgements;
        RetryCount = aprs.RetryCount;
        RetryDelaySeconds = aprs.RetryDelaySeconds;
        SavedPaths.Clear();
        foreach (var p in aprs.SavedPaths)
            SavedPaths.Add(p);
        SelectedSavedPath = aprs.SelectedPath;
    }

    partial void OnBeaconCommentChanged(string value)
    {
        if (value.Length <= AprsCodec.CommentMaxLength)
            return;
        BeaconComment = value[..AprsCodec.CommentMaxLength];
    }

    partial void OnSelectedSavedPathChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            PathInput = value;
    }

    [RelayCommand]
    private void AddPath()
    {
        var path = PathInput.Trim();
        if (string.IsNullOrWhiteSpace(path))
            return;
        if (!SavedPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
            SavedPaths.Add(path);
        SelectedSavedPath = path;
    }

    [RelayCommand]
    private void DeletePath()
    {
        if (SelectedSavedPath is null)
            return;
        SavedPaths.Remove(SelectedSavedPath);
        SelectedSavedPath = SavedPaths.FirstOrDefault();
    }

    public bool TryApply(out string? error)
    {
        ValidationError = null;
        if (string.IsNullOrWhiteSpace(Callsign))
        {
            error = "Callsign is required to transmit.";
            ValidationError = error;
            return false;
        }

        if (!string.IsNullOrWhiteSpace(Location) && !LooksLikeAprsLocation(Location))
        {
            error = "Location should be APRS-style coordinates (e.g. 4903.50N/07201.75W).";
            ValidationError = error;
            return false;
        }

        if (RetryCount < 0)
        {
            error = "Retry count must be 0 or greater.";
            ValidationError = error;
            return false;
        }

        if (RetryDelaySeconds < 0)
        {
            error = "Retry delay must be 0 or greater.";
            ValidationError = error;
            return false;
        }

        // Editable ComboBox can leave PathInput blank on OK; fall back to the selected saved path.
        var path = PathInput.Trim();
        if (string.IsNullOrWhiteSpace(path) && !string.IsNullOrWhiteSpace(SelectedSavedPath))
            path = SelectedSavedPath.Trim();
        if (string.IsNullOrWhiteSpace(path))
            path = AprsSettings.DefaultPaths[0];

        if (!SavedPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
            SavedPaths.Add(path);

        var aprs = _settings.Current.Aprs;
        aprs.Callsign = Callsign.Trim().ToUpperInvariant();
        aprs.Location = Location.Trim();
        var comment = AprsCodec.SanitizeComment(BeaconComment);
        aprs.BeaconComment = string.IsNullOrWhiteSpace(comment) ? "CozmoAPRS" : comment;
        aprs.SelectedPath = path;
        aprs.SendMessageAcknowledgements = SendMessageAcknowledgements;
        aprs.RetryCount = RetryCount;
        aprs.RetryDelaySeconds = RetryDelaySeconds;
        aprs.SavedPaths = new ObservableCollection<string>(SavedPaths);
        _settings.Save();
        error = null;
        return true;
    }

    private static bool LooksLikeAprsLocation(string location)
    {
        // Accept common APRS uncompressed forms; light validation for scaffold.
        // Examples: 4903.50N/07201.75W or 4903.50N\07201.75W-
        return location.Length >= 8 &&
               (location.Contains('/') || location.Contains('\\')) &&
               (location.Contains('N', StringComparison.OrdinalIgnoreCase) ||
                location.Contains('S', StringComparison.OrdinalIgnoreCase));
    }
}
