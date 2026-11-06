using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CozmoAPRS.ViewModels;

namespace CozmoAPRS.Views;

public partial class MainWindow : Window
{
    private const double MinTreeWidth = 160;
    private const double MaxTreeWidth = 640;
    private const double DefaultTreeWidth = 280;
    private const double BottomEpsilon = 8;

    private bool _historyScrollHooked;
    private bool _suppressHistoryScrollTracking;

    public MainWindow()
    {
        InitializeComponent();
        Opened += OnOpenedApplyTreeWidth;
        DataContextChanged += OnDataContextChangedHookHistory;
    }

    private ColumnDefinition TreeColumn => MainSplitGrid.ColumnDefinitions[0];

    private void OnOpenedApplyTreeWidth(object? sender, EventArgs e)
    {
        Opened -= OnOpenedApplyTreeWidth;
        ApplyTreeWidthFromSettings();
        HookHistoryUpdates();
        ScrollHistoryToBottomIfFollowing();
    }

    private void OnDataContextChangedHookHistory(object? sender, EventArgs e) => HookHistoryUpdates();

    private void HookHistoryUpdates()
    {
        if (_historyScrollHooked || DataContext is not MainViewModel vm)
            return;

        vm.HistoryUpdated += (_, _) =>
            Dispatcher.UIThread.Post(ScrollHistoryToBottomIfFollowing, DispatcherPriority.Background);
        _historyScrollHooked = true;
    }

    private void ApplyTreeWidthFromSettings()
    {
        var width = DefaultTreeWidth;
        if (DataContext is MainViewModel vm)
            width = vm.Services.Settings.Current.TreePaneWidth;

        TreeColumn.Width = new GridLength(ClampTreeWidth(width));
    }

    private void OnTreeSplitterPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        PersistTreeWidth();
    }

    private void PersistTreeWidth()
    {
        if (DataContext is not MainViewModel vm)
            return;

        if (!TreeColumn.Width.IsAbsolute)
            return;

        var width = ClampTreeWidth(TreeColumn.Width.Value);
        TreeColumn.Width = new GridLength(width);
        vm.Services.Settings.Current.TreePaneWidth = width;
        vm.Services.Settings.Save();
    }

    private static double ClampTreeWidth(double width) =>
        Math.Clamp(double.IsFinite(width) ? width : DefaultTreeWidth, MinTreeWidth, MaxTreeWidth);

    private void OnExitClick(object? sender, RoutedEventArgs e)
    {
        PersistTreeWidth();
        Close();
    }

    private async void OnTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var call = vm.SelectedNode?.Callsign;
        if (string.IsNullOrWhiteSpace(call))
            return;

        await vm.OpenMessageForCallsignCommand.ExecuteAsync(this);
    }

    private void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete && e.Key != Key.Back)
            return;

        if (DataContext is not MainViewModel vm)
            return;

        if (vm.DeleteSelectedCommand.CanExecute(null))
            vm.DeleteSelectedCommand.Execute(null);

        e.Handled = true;
    }

    private void OnHistoryScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_suppressHistoryScrollTracking || DataContext is not MainViewModel vm)
            return;

        // User scrolled away from bottom → pause auto-follow; at bottom → resume.
        vm.HistoryFollowTail = IsHistoryAtBottom();
    }

    private void ScrollHistoryToBottomIfFollowing()
    {
        if (DataContext is not MainViewModel vm || !vm.HistoryFollowTail)
            return;

        _suppressHistoryScrollTracking = true;
        try
        {
            HistoryScrollViewer.ScrollToEnd();
        }
        finally
        {
            // Allow layout to settle before re-enabling tracking.
            Dispatcher.UIThread.Post(() => _suppressHistoryScrollTracking = false, DispatcherPriority.Background);
        }
    }

    private bool IsHistoryAtBottom()
    {
        var extent = HistoryScrollViewer.Extent.Height;
        var viewport = HistoryScrollViewer.Viewport.Height;
        var offset = HistoryScrollViewer.Offset.Y;
        if (extent <= viewport)
            return true;
        return offset + viewport >= extent - BottomEpsilon;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        PersistTreeWidth();
        base.OnClosing(e);
    }
}
