using System.Collections.ObjectModel;
using Avalonia.Media;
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

    public string NodeKind { get; init; } = "group";
    public string? Callsign { get; init; }
    public object? Payload { get; init; }

    /// <summary>Stable identity for expand/selection restore across tree rebuilds.</summary>
    public string StableKey { get; init; } = string.Empty;

    public ObservableCollection<TreeNodeViewModel> Children { get; } = [];
}
