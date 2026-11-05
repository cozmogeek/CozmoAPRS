using System.Collections.ObjectModel;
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

    public string NodeKind { get; init; } = "group";
    public string? Callsign { get; init; }
    public object? Payload { get; init; }

    public ObservableCollection<TreeNodeViewModel> Children { get; } = [];
}
