using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;
using CozmoAPRS.ViewModels;

namespace CozmoAPRS.Views;

public partial class MainWindow : Window
{
    private const double MinTreeWidth = 160;
    private const double MaxTreeWidth = 640;
    private const double DefaultTreeWidth = 280;
    private const double MinHistoryHeight = 100;
    private const double MaxHistoryHeight = 600;
    private const double DefaultHistoryHeight = 180;
    private const double MinTrafficListHeight = 80;
    private const double MaxTrafficListHeight = 600;
    private const double DefaultTrafficListHeight = 220;
    private const double DefaultWindowWidth = 1100;
    private const double DefaultWindowHeight = 700;
    private const double MaxWindowWidth = 10000;
    private const double MaxWindowHeight = 10000;
    private const double BottomEpsilon = 8;

    private bool _historyScrollHooked;
    private bool _suppressHistoryScrollTracking;
    private MainViewModel? _layoutVm;
    private SelectableTextBlock? _contextCopyTarget;
    private bool _windowBoundsApplied;
    private double _normalWidth = DefaultWindowWidth;
    private double _normalHeight = DefaultWindowHeight;
    private PixelPoint _normalPosition;
    private bool _hasNormalPosition;

    public MainWindow()
    {
        InitializeComponent();
        Opened += OnOpenedApplyLayoutFromSettings;
        DataContextChanged += OnDataContextChangedHookHistory;
        PositionChanged += (_, _) => CaptureNormalWindowBounds();
        PropertyChanged += OnWindowPropertyChangedCaptureBounds;
    }

    private ColumnDefinition TreeColumn => MainSplitGrid.ColumnDefinitions[0];
    private RowDefinition HistoryRow => DetailHistorySplitGrid.RowDefinitions[2];
    private RowDefinition TrafficListRow => TrafficDetailSplitGrid.RowDefinitions[0];
    private RowDefinition TrafficListSplitterRow => TrafficDetailSplitGrid.RowDefinitions[1];

    private void OnOpenedApplyLayoutFromSettings(object? sender, EventArgs e)
    {
        Opened -= OnOpenedApplyLayoutFromSettings;
        ApplyWindowBoundsFromSettings();
        ApplyTreeWidthFromSettings();
        ApplyHistoryHeightFromSettings();
        ApplyTrafficListHeightFromSettings();
        CaptureNormalWindowBounds();
        HookHistoryUpdates();
        RebuildHistoryLogInlines();
        ScrollHistoryToBottomIfFollowing();
    }

    private void OnDataContextChangedHookHistory(object? sender, EventArgs e)
    {
        if (_layoutVm is not null)
            _layoutVm.PropertyChanged -= OnLayoutViewModelPropertyChanged;

        _layoutVm = DataContext as MainViewModel;
        if (_layoutVm is not null)
            _layoutVm.PropertyChanged += OnLayoutViewModelPropertyChanged;

        _historyScrollHooked = false;
        HookHistoryUpdates();
        RebuildHistoryLogInlines();
        ApplyTrafficListHeightFromSettings();
    }

    private void OnWindowPropertyChangedCaptureBounds(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WidthProperty || e.Property == HeightProperty || e.Property == WindowStateProperty)
            CaptureNormalWindowBounds();
    }

    private void OnLayoutViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.HasTrafficList))
            ApplyTrafficListHeightFromSettings();
    }

    private void HookHistoryUpdates()
    {
        if (_historyScrollHooked || DataContext is not MainViewModel vm)
            return;

        vm.HistoryUpdated += (_, _) =>
            Dispatcher.UIThread.Post(() =>
            {
                RebuildHistoryLogInlines();
                ScrollHistoryToBottomIfFollowing();
            }, DispatcherPriority.Loaded);
        _historyScrollHooked = true;
    }

    private void RebuildHistoryLogInlines()
    {
        if (DataContext is not MainViewModel vm)
            return;

        HistoryLogFormatter.RebuildInlines(HistoryLogText.Inlines!, vm.HistoryLines);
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

    private void OnHistorySplitterPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        PersistHistoryHeight();
    }

    private void OnTrafficListSplitterPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        PersistTrafficListHeight();
    }

    private void PersistTreeWidth()
    {
        if (DataContext is not MainViewModel vm)
            return;

        if (!WriteTreeWidth(vm.Services.Settings.Current))
            return;

        vm.Services.Settings.Save();
    }

    private void ApplyHistoryHeightFromSettings()
    {
        var height = DefaultHistoryHeight;
        if (DataContext is MainViewModel vm)
            height = vm.Services.Settings.Current.HistoryPaneHeight;

        HistoryRow.Height = new GridLength(ClampHistoryHeight(height));
    }

    private void PersistHistoryHeight()
    {
        if (DataContext is not MainViewModel vm)
            return;

        if (!WriteHistoryHeight(vm.Services.Settings.Current))
            return;

        vm.Services.Settings.Save();
    }

    private void ApplyTrafficListHeightFromSettings()
    {
        if (DataContext is MainViewModel vm && vm.HasTrafficList)
        {
            var height = vm.Services.Settings.Current.TrafficListPaneHeight;
            TrafficListRow.Height = new GridLength(ClampTrafficListHeight(height));
            TrafficListSplitterRow.Height = new GridLength(5);
            return;
        }

        // Collapse without writing 0 into settings — details take the full pane.
        TrafficListRow.Height = new GridLength(0);
        TrafficListSplitterRow.Height = new GridLength(0);
    }

    private void PersistTrafficListHeight()
    {
        if (DataContext is not MainViewModel vm || !vm.HasTrafficList)
            return;

        if (!WriteTrafficListHeight(vm.Services.Settings.Current))
            return;

        vm.Services.Settings.Save();
    }

    private void ApplyWindowBoundsFromSettings()
    {
        if (_windowBoundsApplied || DataContext is not MainViewModel vm)
            return;

        var s = vm.Services.Settings.Current;
        var width = ClampWindowWidth(s.WindowWidth);
        var height = ClampWindowHeight(s.WindowHeight);

        Width = width;
        Height = height;
        _normalWidth = width;
        _normalHeight = height;

        if (s.WindowX is int x && s.WindowY is int y)
        {
            var pos = new PixelPoint(x, y);
            if (IsPositionVisibleOnAnyScreen(pos, width, height))
            {
                Position = pos;
                _normalPosition = pos;
                _hasNormalPosition = true;
            }
        }

        if (s.WindowMaximized)
            WindowState = WindowState.Maximized;

        _windowBoundsApplied = true;
    }

    private void CaptureNormalWindowBounds()
    {
        if (!_windowBoundsApplied || WindowState != WindowState.Normal)
            return;

        if (double.IsFinite(Width) && Width > 0)
            _normalWidth = Width;
        if (double.IsFinite(Height) && Height > 0)
            _normalHeight = Height;

        _normalPosition = Position;
        _hasNormalPosition = true;
    }

    private void WriteWindowBounds(AppSettings settings)
    {
        // Never persist minimized chrome; keep last normal size and whether we were maximized.
        if (WindowState == WindowState.Minimized)
            return;

        CaptureNormalWindowBounds();

        settings.WindowWidth = ClampWindowWidth(_normalWidth);
        settings.WindowHeight = ClampWindowHeight(_normalHeight);
        if (_hasNormalPosition)
        {
            settings.WindowX = _normalPosition.X;
            settings.WindowY = _normalPosition.Y;
        }

        settings.WindowMaximized = WindowState == WindowState.Maximized;
    }

    private bool WriteTreeWidth(AppSettings settings)
    {
        if (!TreeColumn.Width.IsAbsolute)
            return false;

        var width = ClampTreeWidth(TreeColumn.Width.Value);
        TreeColumn.Width = new GridLength(width);
        settings.TreePaneWidth = width;
        return true;
    }

    private bool WriteHistoryHeight(AppSettings settings)
    {
        if (!HistoryRow.Height.IsAbsolute)
            return false;

        var height = ClampHistoryHeight(HistoryRow.Height.Value);
        HistoryRow.Height = new GridLength(height);
        settings.HistoryPaneHeight = height;
        return true;
    }

    private bool WriteTrafficListHeight(AppSettings settings)
    {
        if (DataContext is not MainViewModel { HasTrafficList: true })
            return false;

        if (!TrafficListRow.Height.IsAbsolute || TrafficListRow.Height.Value <= 0)
            return false;

        var height = ClampTrafficListHeight(TrafficListRow.Height.Value);
        TrafficListRow.Height = new GridLength(height);
        settings.TrafficListPaneHeight = height;
        return true;
    }

    private void PersistAllLayout()
    {
        if (DataContext is not MainViewModel vm)
            return;

        var settings = vm.Services.Settings.Current;
        WriteTreeWidth(settings);
        WriteHistoryHeight(settings);
        WriteTrafficListHeight(settings);
        WriteWindowBounds(settings);
        vm.Services.Settings.Save();
    }

    private bool IsPositionVisibleOnAnyScreen(PixelPoint position, double width, double height)
    {
        var screens = Screens?.All;
        if (screens is null || screens.Count == 0)
            return true;

        var size = new PixelSize(
            Math.Max(1, (int)Math.Round(width)),
            Math.Max(1, (int)Math.Round(height)));
        var windowRect = new PixelRect(position, size);
        foreach (var screen in screens)
        {
            if (screen.WorkingArea.Intersects(windowRect))
                return true;
        }

        return false;
    }

    private double ClampWindowWidth(double width) =>
        Math.Clamp(double.IsFinite(width) ? width : DefaultWindowWidth, MinWidth, MaxWindowWidth);

    private double ClampWindowHeight(double height) =>
        Math.Clamp(double.IsFinite(height) ? height : DefaultWindowHeight, MinHeight, MaxWindowHeight);

    private static double ClampTreeWidth(double width) =>
        Math.Clamp(double.IsFinite(width) ? width : DefaultTreeWidth, MinTreeWidth, MaxTreeWidth);

    private static double ClampHistoryHeight(double height) =>
        Math.Clamp(double.IsFinite(height) ? height : DefaultHistoryHeight, MinHistoryHeight, MaxHistoryHeight);

    private static double ClampTrafficListHeight(double height) =>
        Math.Clamp(double.IsFinite(height) ? height : DefaultTrafficListHeight, MinTrafficListHeight, MaxTrafficListHeight);

    private void OnExitClick(object? sender, RoutedEventArgs e)
    {
        PersistAllLayout();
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

    private async void OnTrafficListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var item = ResolveTrafficListItemFromVisual(e.Source) ?? vm.SelectedTrafficItem;
        if (item is null)
            return;

        vm.SelectedTrafficItem = item;
        await vm.ReplyToTrafficRowAsync(this, item);
        e.Handled = true;
    }

    private static TrafficListItemViewModel? ResolveTrafficListItemFromVisual(object? source)
    {
        for (Visual? v = source as Visual; v is not null; v = v.GetVisualParent())
        {
            if (v is Control { DataContext: TrafficListItemViewModel row })
                return row;
        }

        return null;
    }

    private static TrafficListItemViewModel? ResolveTrafficListItem(object? sender)
    {
        if (sender is ContextMenu cm)
        {
            if (cm.DataContext is TrafficListItemViewModel fromMenu)
                return fromMenu;
            if (cm.PlacementTarget is not null)
                return ResolveTrafficListItemFromVisual(cm.PlacementTarget);
        }

        if (sender is MenuItem mi)
        {
            if (mi.DataContext is TrafficListItemViewModel fromItem)
                return fromItem;
            var menu = mi.Parent as ContextMenu ?? mi.FindAncestorOfType<ContextMenu>();
            return ResolveTrafficListItem(menu);
        }

        return ResolveTrafficListItemFromVisual(sender);
    }

    private void OnTrafficListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Guarantee Outbox Re-send even when child TextBlocks don't surface Border.ContextMenu.
        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
            return;
        if (DataContext is not MainViewModel vm)
            return;

        var item = ResolveTrafficListItemFromVisual(e.Source);
        if (item is null || !item.IsOutgoingMessage)
            return;

        vm.SelectedTrafficItem = item;
        var menu = new ContextMenu();
        var resend = new MenuItem { Header = "Re-send" };
        resend.Click += OnResendOutboxClick;
        menu.Items.Add(resend);
        menu.DataContext = item;
        if (e.Source is Control anchor)
        {
            menu.Open(anchor);
            e.Handled = true;
        }
    }

    private void OnTrafficListContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // Only Outbox/Sent (TX) rows — not Direct Inbox RX, overheard, or beacons.
        var item = ResolveTrafficListItem(sender);
        if (DataContext is MainViewModel vm && item is not null)
            vm.SelectedTrafficItem = item;

        // If we cannot resolve yet, allow the menu (click handler still gates).
        if (item is not null && !item.IsOutgoingMessage)
            e.Cancel = true;
    }

    private async void OnResendOutboxClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var item = ResolveTrafficListItem(sender) ?? vm.SelectedTrafficItem;
        if (!vm.CanResendOutboxMessage(item))
            return;

        await vm.ResendOutboxMessageAsync(this, item);
    }

    private void OnTreeContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var node = (sender as ContextMenu)?.DataContext as TreeNodeViewModel
                   ?? ((sender as ContextMenu)?.PlacementTarget as Control)?.DataContext as TreeNodeViewModel;
        if (node is null)
            return;

        if (DataContext is MainViewModel vm)
            vm.SelectedNode = node;
    }

    private async void OnTreeResendOutboxClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var node = (sender as MenuItem)?.DataContext as TreeNodeViewModel
                   ?? vm.SelectedNode;
        if (node is not { CanResendLast: true })
            return;

        await vm.ResendLatestOutboxForCallsignAsync(this, node.Callsign);
    }

    private async void OnHistoryLineDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not TextBlock tb)
            return;

        var text = tb.Inlines?.Text ?? tb.Text;
        if (string.IsNullOrEmpty(text))
            return;

        // Prefer not navigating away when the user is selecting text to copy.
        if (sender is SelectableTextBlock { SelectionStart: var a, SelectionEnd: var b } && a != b)
            return;

        var index = UiTextHitTest.GetCharacterIndexAt(tb, e.GetPosition(tb));
        var context = DataContext is MainViewModel vm ? vm.SelectedNode?.Callsign ?? vm.ReplyCallsign : null;

        if (await TryOpenAprsFiFromTextAsync(text, index, context))
            e.Handled = true;
    }

    private async void OnLogCopyClick(object? sender, RoutedEventArgs e)
    {
        var stb = ResolveSelectableTextTarget(sender);
        if (stb.SelectionStart != stb.SelectionEnd)
        {
            stb.Copy();
            return;
        }

        // No selection: copy the full content of the resolved target only (never a different pane).
        await CopyTextAsync(stb.Inlines?.Text ?? stb.Text);
    }

    private async void OnLogCopyLineClick(object? sender, RoutedEventArgs e)
    {
        var stb = ResolveSelectableTextTarget(sender);
        var full = stb.Inlines?.Text ?? stb.Text ?? string.Empty;
        var index = stb.SelectionStart;
        if (stb.SelectionStart != stb.SelectionEnd)
            index = Math.Min(stb.SelectionStart, stb.SelectionEnd);
        await CopyTextAsync(HistoryLogFormatter.GetLineAt(full, index));
    }

    private void OnLogSelectAllClick(object? sender, RoutedEventArgs e)
    {
        var stb = ResolveSelectableTextTarget(sender);
        stb.Focus();
        stb.SelectAll();
    }

    /// <summary>
    /// SelectableTextBlock can paint a selection without taking keyboard focus; Ctrl+C then
    /// hits the previously focused Log. Force focus so copy/hotkeys target this block.
    /// </summary>
    private void OnSelectableTextPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is SelectableTextBlock stb && !stb.IsKeyboardFocusWithin)
            stb.Focus();
    }

    private void OnSelectableTextContextMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _contextCopyTarget = (sender as ContextMenu)?.PlacementTarget as SelectableTextBlock;
    }

    private void OnSelectableTextContextMenuClosed(object? sender, RoutedEventArgs e)
    {
        // Click handlers run before Closed; clear on the next input pass so Copy still sees the target.
        Dispatcher.UIThread.Post(() => _contextCopyTarget = null, DispatcherPriority.Input);
    }

    private SelectableTextBlock ResolveSelectableTextTarget(object? sender)
    {
        if (TryGetSelectableTextFromMenu(sender, out var fromMenu))
            return fromMenu;

        if (_contextCopyTarget is not null)
            return _contextCopyTarget;

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (focused is SelectableTextBlock focusedStb)
            return focusedStb;

        // Context-menu click can move focus off the text block while selection remains.
        SelectableTextBlock? logWithSelection = null;
        foreach (var stb in this.GetVisualDescendants().OfType<SelectableTextBlock>())
        {
            if (stb.SelectionStart == stb.SelectionEnd)
                continue;
            if (!ReferenceEquals(stb, HistoryLogText))
                return stb;
            logWithSelection = stb;
        }

        return logWithSelection ?? HistoryLogText;
    }

    private static bool TryGetSelectableTextFromMenu(object? sender, out SelectableTextBlock stb)
    {
        stb = null!;
        if (sender is not MenuItem item)
            return false;

        var menu = item.Parent as ContextMenu ?? item.FindAncestorOfType<ContextMenu>();
        if (menu?.PlacementTarget is not SelectableTextBlock target)
            return false;

        stb = target;
        return true;
    }

    private async Task CopyTextAsync(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
            return;

        await clipboard.SetTextAsync(text);
    }

    private async void OnDetailBodyDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not TextBlock tb || string.IsNullOrEmpty(tb.Text))
            return;

        // Prefer not navigating away when the user is selecting text to copy.
        if (sender is SelectableTextBlock { SelectionStart: var a, SelectionEnd: var b } && a != b)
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

        // Always remove the whole selected station/thread — never a single list row.
        if (vm.DeleteSelectedStationCommand.CanExecute(null))
            vm.DeleteSelectedStationCommand.Execute(null);

        e.Handled = true;
    }

    private void OnHistoryScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_suppressHistoryScrollTracking || DataContext is not MainViewModel vm)
            return;

        // New history lines grow Extent before Offset catches up. That must not clear
        // follow-tail — otherwise auto-scroll never runs. Keep following and re-pin.
        if (e.ExtentDelta.Y > 0 && Math.Abs(e.OffsetDelta.Y) < 0.5)
        {
            if (vm.HistoryFollowTail)
                Dispatcher.UIThread.Post(ScrollHistoryToBottomIfFollowing, DispatcherPriority.Loaded);
            return;
        }

        // Real user scroll (or programmatic offset change): pause when not at bottom.
        vm.HistoryFollowTail = IsHistoryAtBottom();
    }

    private void ScrollHistoryToBottomIfFollowing()
    {
        if (DataContext is not MainViewModel vm || !vm.HistoryFollowTail)
            return;

        _suppressHistoryScrollTracking = true;
        try
        {
            // Scroll twice across layout passes so newly measured items are included.
            HistoryScrollViewer.ScrollToEnd();
            Dispatcher.UIThread.Post(() =>
            {
                if (DataContext is MainViewModel follow && follow.HistoryFollowTail)
                    HistoryScrollViewer.ScrollToEnd();
                _suppressHistoryScrollTracking = false;
            }, DispatcherPriority.Loaded);
        }
        catch
        {
            _suppressHistoryScrollTracking = false;
            throw;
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
        PersistAllLayout();
        base.OnClosing(e);
    }
}
