using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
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

        var point = e.GetPosition(tb);
        var index = GetCharacterIndexAt(tb, point);
        if (!HistoryCallsign.TryGetAt(tb.Text, index, out var callsign))
            return;

        e.Handled = true;
        var uri = new Uri(HistoryCallsign.BuildAprsFiRawUrl(callsign));
        var top = TopLevel.GetTopLevel(this);
        if (top is not null)
        {
            await top.Launcher.LaunchUriAsync(uri);
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = uri.AbsoluteUri,
            UseShellExecute = true
        });
    }

    /// <summary>Map a pointer X (relative to the TextBlock) to a character index.</summary>
    private static int GetCharacterIndexAt(TextBlock tb, Point point)
    {
        var text = tb.Text ?? string.Empty;
        if (text.Length == 0)
            return 0;

        var x = point.X - tb.Padding.Left;
        if (x <= 0)
            return 0;

        var typeface = new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch);
        using var layout = new TextLayout(text, typeface, tb.FontSize, Brushes.Transparent);

        if (layout.TextLines.Count == 0)
            return 0;

        var hit = layout.TextLines[0].GetCharacterHitFromDistance(x);
        var index = hit.FirstCharacterIndex;
        if (hit.TrailingLength > 0)
            index += hit.TrailingLength;

        return Math.Clamp(index, 0, Math.Max(0, text.Length - 1));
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
