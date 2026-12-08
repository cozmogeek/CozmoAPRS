using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CozmoAPRS.ViewModels;

public partial class TreeNodeViewModel : ViewModelBase
{
    private static readonly IBrush DefaultCallsignBrush =
        new SolidColorBrush(Colors.White);

    private static readonly IBrush DirectHeardBrush =
        new SolidColorBrush(Color.Parse("#22C55E")); // green

    private static readonly IBrush ViaAllowListBrush =
        new SolidColorBrush(Color.Parse("#EAB308")); // yellow

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string? _detail;

    [ObservableProperty]
    private bool _isExpanded = true;

    /// <summary>True when an unread inbound message or beacon is waiting for this callsign/thread.</summary>
    [ObservableProperty]
    private bool _hasUnread;

    /// <summary>
    /// RF-path highlight for callsign/thread nodes (green = direct, yellow = allow-list digi).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleForeground))]
    private TreeCallsignHighlight _highlight;

    /// <summary>White by default; green = direct; yellow = allow-list digi.</summary>
    public IBrush TitleForeground => Highlight switch
    {
        TreeCallsignHighlight.Direct => DirectHeardBrush,
        TreeCallsignHighlight.ViaAllowList => ViaAllowListBrush,
        _ => DefaultCallsignBrush
    };

    /// <summary>Latest known APRS symbol for this callsign (shown right of the title).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSymbol))]
    private Bitmap? _symbolImage;

    public bool HasSymbol => SymbolImage is not null;

    public string NodeKind { get; init; } = "group";
    public string? Callsign { get; init; }
    public object? Payload { get; init; }

    /// <summary>Outbox callsign folders expose Re-send on the tree context menu.</summary>
    public bool CanResendLast =>
        NodeKind == "outbox-call" && !string.IsNullOrWhiteSpace(Callsign);

    /// <summary>Stable identity for expand/selection restore across tree rebuilds.</summary>
    public string StableKey { get; init; } = string.Empty;

    public ObservableCollection<TreeNodeViewModel> Children { get; } = [];
}
