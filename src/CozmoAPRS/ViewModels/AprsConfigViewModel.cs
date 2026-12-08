using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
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
    [NotifyPropertyChangedFor(nameof(CqMessageToolTip))]
    private string _gridsquare = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CqMessageLengthHint))]
    [NotifyPropertyChangedFor(nameof(CqMessageToolTip))]
    private string _cqMessage = string.Empty;

    [ObservableProperty]
    private string _location = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BeaconCommentLengthHint))]
    private string _beaconComment = "CozmoAPRS";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSymbolPreview))]
    [NotifyPropertyChangedFor(nameof(SymbolPreviewHint))]
    private string _symbolTable = "/";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSymbolPreview))]
    [NotifyPropertyChangedFor(nameof(SymbolPreviewHint))]
    private string _symbolCode = "d";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSymbolPreview))]
    private Bitmap? _symbolPreview;

    [ObservableProperty]
    private string _pathInput = "ARISS,DP0SNX";

    [ObservableProperty]
    private string? _selectedSavedPath;

    [ObservableProperty]
    private bool _sendMessageAcknowledgements = true;

    [ObservableProperty]
    private bool _showAckMessagesInTraffic;

    [ObservableProperty]
    private int _retryCount = 3;

    [ObservableProperty]
    private int _retryDelaySeconds = 15;

    [ObservableProperty]
    private string? _validationError;

    public ObservableCollection<string> SavedPaths { get; } = [];

    /// <summary>Display labels for primary/alternate symbol tables.</summary>
    public IReadOnlyList<string> SymbolTableChoices { get; } =
    [
        "/  Primary",
        "\\  Alternate"
    ];

    public string BeaconCommentLengthHint =>
        $"{BeaconComment?.Length ?? 0}/{AprsCodec.CommentMaxLength} characters (APRS max)";

    public string CqMessageLengthHint =>
        $"{CqMessage?.Length ?? 0}/{AprsSettings.CqMessageMaxLength} characters " +
        $"(leaves room for \" @ GRID\" within {AprsCodec.MessageTextMaxLength})";

    public string CqMessageToolTip =>
        AprsSettings.BuildCqFormatToolTip(CqMessage, Gridsquare) + " (F2).";

    public bool HasSymbolPreview => SymbolPreview is not null;

    public string SymbolPreviewHint
    {
        get
        {
            var table = ResolveUiSymbolTable();
            var code = ResolveUiSymbolCode();
            return AprsSymbolCatalog.Describe(table, code);
        }
    }

    public AprsConfigViewModel(SettingsService settings)
    {
        _settings = settings;
        LoadFrom(settings.Current.Aprs);
    }

    private void LoadFrom(AprsSettings aprs)
    {
        Callsign = aprs.Callsign;
        Gridsquare = aprs.Gridsquare ?? string.Empty;
        CqMessage = AprsSettings.NormalizeCqMessage(aprs.CqMessage);
        Location = aprs.Location;
        BeaconComment = string.IsNullOrWhiteSpace(aprs.BeaconComment)
            ? "CozmoAPRS"
            : AprsCodec.SanitizeComment(aprs.BeaconComment);

        // Persisted table/code; if still defaults but Location embeds another symbol, seed from Location.
        var table = aprs.ResolveSymbolTable();
        var code = aprs.ResolveSymbolCode();
        if ((string.IsNullOrWhiteSpace(aprs.SymbolCode) || aprs.SymbolCode == "d") &&
            AprsCodec.TryNormalizeUncompressed(aprs.Location ?? string.Empty, out var normalized) &&
            normalized.Length >= 19)
        {
            var embeddedTable = normalized[8];
            var embeddedCode = normalized[18];
            if (embeddedCode != 'd')
            {
                if (embeddedTable is '/' or '\\')
                    table = embeddedTable;
                code = embeddedCode;
            }
        }

        SymbolTable = table == '\\' ? "\\  Alternate" : "/  Primary";
        SymbolCode = code.ToString();
        RefreshSymbolPreview();

        PathInput = aprs.SelectedPath;
        SendMessageAcknowledgements = aprs.SendMessageAcknowledgements;
        ShowAckMessagesInTraffic = aprs.ShowAckMessagesInTraffic;
        RetryCount = aprs.RetryCount;
        RetryDelaySeconds = aprs.RetryDelaySeconds;
        SavedPaths.Clear();
        foreach (var p in aprs.SavedPaths)
            SavedPaths.Add(p);
        SelectedSavedPath = aprs.SelectedPath;
    }

    partial void OnBeaconCommentChanged(string value)
    {
        if (value is null || value.Length <= AprsCodec.CommentMaxLength)
            return;
        BeaconComment = value[..AprsCodec.CommentMaxLength];
    }

    partial void OnCqMessageChanged(string value)
    {
        if (value is null || value.Length <= AprsSettings.CqMessageMaxLength)
            return;
        CqMessage = value[..AprsSettings.CqMessageMaxLength];
    }

    partial void OnSymbolTableChanged(string value) => RefreshSymbolPreview();

    partial void OnSymbolCodeChanged(string value)
    {
        if (value is { Length: > 1 })
            SymbolCode = value[..1];
        RefreshSymbolPreview();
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

        if (!AprsSettings.IsValidGridsquare(Gridsquare))
        {
            error = "Gridsquare must be a 4-character Maidenhead field square (e.g. CN87).";
            ValidationError = error;
            return false;
        }

        if (!string.IsNullOrWhiteSpace(Location) && !LooksLikeAprsLocation(Location))
        {
            error = "Location should be APRS-style coordinates (e.g. 4903.50N/07201.75W).";
            ValidationError = error;
            return false;
        }

        var table = ResolveUiSymbolTable();
        var code = ResolveUiSymbolCode();
        if (SymbolCode.Trim().Length == 0)
        {
            error = "Symbol code is required (one printable APRS character after longitude).";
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
        var previousCallsign = aprs.Callsign;
        aprs.Callsign = Callsign.Trim().ToUpperInvariant();
        // Keep APRS-IS login at base-10 when empty or still on the previous auto default.
        _settings.Current.AprsIs.SyncLoginCallsignWithRfCallsign(previousCallsign, aprs.Callsign);
        aprs.Gridsquare = AprsSettings.NormalizeGridsquare(Gridsquare);
        aprs.CqMessage = AprsSettings.NormalizeCqMessage(CqMessage);
        aprs.SymbolTable = table.ToString();
        aprs.SymbolCode = code.ToString();

        // Keep Location lat/lon in sync with the configured table/code for uncompressed forms.
        var location = Location.Trim();
        if (AprsCodec.TryNormalizeUncompressed(location, out var normalized, table, code, forceSymbol: true))
            location = normalized;
        aprs.Location = location;

        var comment = AprsCodec.SanitizeComment(BeaconComment);
        aprs.BeaconComment = string.IsNullOrWhiteSpace(comment) ? "CozmoAPRS" : comment;
        aprs.SelectedPath = path;
        aprs.SendMessageAcknowledgements = SendMessageAcknowledgements;
        aprs.ShowAckMessagesInTraffic = ShowAckMessagesInTraffic;
        aprs.RetryCount = RetryCount;
        aprs.RetryDelaySeconds = RetryDelaySeconds;
        aprs.SavedPaths = new ObservableCollection<string>(SavedPaths);
        _settings.Save();
        error = null;
        return true;
    }

    /// <summary>Apply a selection from the hessu symbol picker into the config fields.</summary>
    public void ApplyPickedSymbol(char table, char code)
    {
        SymbolTable = table == '\\' ? "\\  Alternate" : "/  Primary";
        SymbolCode = AprsCodec.NormalizeSymbolCode(code).ToString();
        RefreshSymbolPreview();
    }

    public char CurrentSymbolTable => ResolveUiSymbolTable();
    public char CurrentSymbolCode => ResolveUiSymbolCode();

    private void RefreshSymbolPreview()
    {
        try
        {
            SymbolPreview = AprsSymbolCatalog.GetIcon(ResolveUiSymbolTable(), ResolveUiSymbolCode(), size: 48);
        }
        catch
        {
            SymbolPreview = null;
        }
    }

    private char ResolveUiSymbolTable()
    {
        var text = (SymbolTable ?? string.Empty).Trim();
        if (text.StartsWith('\\'))
            return '\\';
        if (text.StartsWith('/'))
            return '/';
        return AprsCodec.DefaultSymbolTable;
    }

    private char ResolveUiSymbolCode()
    {
        var text = (SymbolCode ?? string.Empty).Trim();
        if (text.Length == 0)
            return AprsCodec.DefaultSymbolCode;
        return AprsCodec.NormalizeSymbolCode(text[0]);
    }

    private static bool LooksLikeAprsLocation(string location)
    {
        // Accept common APRS uncompressed forms; light validation for scaffold.
        // Examples: 4903.50N/07201.75W or 4903.50N/07201.75Wd
        return location.Length >= 8 &&
               (location.Contains('/') || location.Contains('\\')) &&
               (location.Contains('N', StringComparison.OrdinalIgnoreCase) ||
                location.Contains('S', StringComparison.OrdinalIgnoreCase));
    }
}
