using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CozmoAPRS.Protocol;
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

    private async void OnHistoryLineDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not TextBlock tb || string.IsNullOrEmpty(tb.Text))
            return;

        var index = UiTextHitTest.GetCharacterIndexAt(tb, e.GetPosition(tb));
        var context = DataContext is MainViewModel vm ? vm.SelectedNode?.Callsign ?? vm.ReplyCallsign : null;

        if (await TryOpenAprsFiFromTextAsync(tb.Text, index, context))
            e.Handled = true;
    }

    private async void OnDetailBodyDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not TextBlock tb || string.IsNullOrEmpty(tb.Text))
            return;

        var index = UiTextHitTest.GetCharacterIndexAt(tb, e.GetPosition(tb));
        var context = DataContext is MainViewModel vm ? vm.SelectedNode?.Callsign ?? vm.ReplyCallsign : null;

        if (await TryOpenAprsFiFromTextAsync(tb.Text, index, context))
            e.Handled = true;
    }

    private async void OnDetailTitleDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not TextBlock tb || string.IsNullOrEmpty(tb.Text))
            return;

        var index = UiTextHitTest.GetCharacterIndexAt(tb, e.GetPosition(tb));
        var context = DataContext is MainViewModel vm ? vm.SelectedNode?.Callsign ?? vm.ReplyCallsign : null;

        if (await TryOpenAprsFiFromTextAsync(tb.Text, index, context))
            e.Handled = true;
    }

    /// <summary>
    /// GPS coords → aprs.fi map for associated callsign; bare callsign → aprs.fi raw packets.
    /// </summary>
    private async Task<bool> TryOpenAprsFiFromTextAsync(string text, int charIndex, string? contextCallsign)
    {
        if (AprsCoordinate.TryGetAt(text, charIndex, out _) &&
            AprsCoordinate.TryResolveCallsign(text, contextCallsign, out var mapCall))
        {
            await AprsFiBrowser.OpenAsync(this, HistoryCallsign.BuildAprsFiMapUrl(mapCall));
            return true;
        }

        if (HistoryCallsign.TryGetAt(text, charIndex, out var rawCall))
        {
            await AprsFiBrowser.OpenAsync(this, HistoryCallsign.BuildAprsFiRawUrl(rawCall));
            return true;
        }

        return false;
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
