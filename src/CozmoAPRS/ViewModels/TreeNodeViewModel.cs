using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CozmoAPRS.ViewModels;

public partial class TreeNodeViewModel : ViewModelBase
{
    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string? _detail;

    [ObservableProperty]
    private bool _isExpanded = true;

    /// <summary>
    /// Bold callsign/thread nodes when any heard (RX) child was direct RF (empty digi path).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleFontWeight))]
    private bool _emphasizeDirect;

    public FontWeight TitleFontWeight => EmphasizeDirect ? FontWeight.Bold : FontWeight.Normal;

    /// <summary>Latest known APRS symbol for this callsign (shown right of the title).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSymbol))]
    private Bitmap? _symbolImage;

    public bool HasSymbol => SymbolImage is not null;

    public string NodeKind { get; init; } = "group";
    public string? Callsign { get; init; }
    public object? Payload { get; init; }

    /// <summary>Stable identity for expand/selection restore across tree rebuilds.</summary>
    public string StableKey { get; init; } = string.Empty;

    public ObservableCollection<TreeNodeViewModel> Children { get; } = [];
}
