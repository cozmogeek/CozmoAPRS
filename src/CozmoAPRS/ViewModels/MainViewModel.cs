using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CozmoAPRS.Models;
using CozmoAPRS.Protocol;
using CozmoAPRS.Services;
using CozmoAPRS.Views;

namespace CozmoAPRS.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly AppServices _services;

    [ObservableProperty]
    private string _detailTitle = "Select a conversation, message, or beacon";

    [ObservableProperty]
    private string _detailBody = string.Empty;

    /// <summary>Structured From/To/… rows for a single message or beacon selection.</summary>
    public ObservableCollection<DetailField> DetailFields { get; } = [];

    [ObservableProperty]
    private string _detailRaw = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlainDetail))]
    private bool _hasStructuredDetail;

    public bool HasPlainDetail => !HasStructuredDetail;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetailSymbol))]
    private Bitmap? _detailSymbolImage;

    [ObservableProperty]
    private string _detailSymbolCaption = string.Empty;

    public bool HasDetailSymbol => DetailSymbolImage is not null;

    [ObservableProperty]
    private bool _historyFollowTail = true;

    [ObservableProperty]
    private string _statusClock = UtcTimestamp.NowFormatted();

    [ObservableProperty]
    private string _aprsIsStatusText = "APRS-IS Disconnected";

    [ObservableProperty]
    private string _tncStatusText = "TNC Disconnected";

    [ObservableProperty]
    private ConnectionState _aprsIsState = ConnectionState.Disconnected;

    [ObservableProperty]
    private ConnectionState _tncState = ConnectionState.Disconnected;

    [ObservableProperty]
    private TreeNodeViewModel? _selectedNode;

    [ObservableProperty]
    private bool _canReply;

    [ObservableProperty]
    private string? _replyCallsign;

    [ObservableProperty]
    private bool _onlyShowDirectPackets;

    [ObservableProperty]
    private bool _rxLit;

    /// <summary>Brush for the RX stoplight (avoids converter timing issues with the pulse).</summary>
    [ObservableProperty]
    private Avalonia.Media.IBrush _rxBrush =
        new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#6B7280"));

    /// <summary>Brush for the APRS-IS stoplight (supports brief yellowish-green activity flash).</summary>
    [ObservableProperty]
    private Avalonia.Media.IBrush _aprsIsBrush =
        new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#EF4444"));

    /// <summary>Brush for the TNC stoplight (yellow Connecting, green Connected).</summary>
    [ObservableProperty]
    private Avalonia.Media.IBrush _tncBrush =
        new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#EF4444"));

    public ObservableCollection<TreeNodeViewModel> RootNodes { get; } = [];

    public ObservableCollection<HistoryLineEntry> HistoryLines => _services.Messages.HistoryLines;

    public event EventHandler? HistoryUpdated;

    private static readonly Avalonia.Media.IBrush AprsIsConnectedBrush =
        new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#22C55E"));
    private static readonly Avalonia.Media.IBrush AprsIsConnectingBrush =
        new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#EAB308"));
    private static readonly Avalonia.Media.IBrush AprsIsDisconnectedBrush =
        new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#EF4444"));
    private static readonly Avalonia.Media.IBrush AprsIsActivityBrush =
        new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#A3E635")); // yellowish-green
    private static readonly Avalonia.Media.IBrush TncConnectedBrush =
        new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#22C55E"));
    private static readonly Avalonia.Media.IBrush TncConnectingBrush =
        new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#EAB308")); // yellow
    private static readonly Avalonia.Media.IBrush TncDisconnectedBrush =
        new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#EF4444"));

    private readonly TreeNodeViewModel _directInbox;
    private readonly TreeNodeViewModel _messagesRoot;
    private readonly TreeNodeViewModel _beaconsRoot;
    private readonly TreeNodeViewModel _outboxRoot;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _rxPulseTimer;
    private readonly DispatcherTimer _aprsIsPulseTimer;
    private bool _aprsIsActivityLit;

    public MainViewModel() : this(new AppServices())
    {
    }

    public MainViewModel(AppServices services)
    {
        _services = services;

        _directInbox = new TreeNodeViewModel { Title = "Direct Inbox", NodeKind = "group", IsExpanded = true, StableKey = "group|Direct Inbox" };
        _messagesRoot = new TreeNodeViewModel { Title = "Messages", NodeKind = "group", IsExpanded = true, StableKey = "group|Messages" };
        _beaconsRoot = new TreeNodeViewModel { Title = "Beacons", NodeKind = "group", IsExpanded = true, StableKey = "group|Beacons" };
        _outboxRoot = new TreeNodeViewModel { Title = "Outbox", NodeKind = "group", IsExpanded = true, StableKey = "group|Outbox" };

        RootNodes.Add(_directInbox);
        RootNodes.Add(_messagesRoot);
        RootNodes.Add(_beaconsRoot);
        RootNodes.Add(_outboxRoot);

        OnlyShowDirectPackets = _services.Settings.Current.OnlyShowDirectPackets;

        _services.Tnc.StateChanged += (_, _) => RefreshConnectionStatus();
        _services.AprsIs.StateChanged += (_, _) => RefreshConnectionStatus();
        _services.AprsIs.ServerActivity += (_, _) =>
            Dispatcher.UIThread.Post(PulseAprsIsActivity);

        // Incremental tree updates — avoid full rebuild/sort on every RF packet (overnight hang / RAM).
        _services.Messages.ItemAdded += (_, item) =>
            Dispatcher.UIThread.Post(() => UpsertTrafficItem(item));
        _services.Messages.ItemRemoved += (_, item) =>
            Dispatcher.UIThread.Post(() => RemoveTrafficItem(item));
        _services.Messages.TrafficReset += (_, _) =>
            Dispatcher.UIThread.Post(RebuildTree);
        _services.Messages.LogUpdated += (_, _) =>
            Dispatcher.UIThread.Post(() => HistoryUpdated?.Invoke(this, EventArgs.Empty));

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => StatusClock = UtcTimestamp.NowFormatted();
        _clockTimer.Start();

        _rxPulseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _rxPulseTimer.Tick += (_, _) =>
        {
            _rxPulseTimer.Stop();
            RxLit = false;
        };
        _services.Messages.RfPacketHeard += (_, _) =>
            Dispatcher.UIThread.Post(PulseRxIndicator);

        _aprsIsPulseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _aprsIsPulseTimer.Tick += (_, _) =>
        {
            _aprsIsPulseTimer.Stop();
            _aprsIsActivityLit = false;
            AprsIsBrush = BrushForAprsIsState(AprsIsState);
        };

        // Only seed demo traffic when nothing was restored from messages.json.
        if (!_services.Messages.LoadedFromDisk &&
            _services.Messages.Messages.Count == 0 &&
            _services.Messages.Beacons.Count == 0)
        {
            SeedDemoTraffic();
        }

        RebuildTree();
        RefreshConnectionStatus();
        _ = _services.StartAsync();
    }

    public AppServices Services => _services;

    private void PulseRxIndicator()
    {
        RxLit = true;
        RxBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#22C55E"));
        _rxPulseTimer.Stop();
        _rxPulseTimer.Start();
    }

    private void PulseAprsIsActivity()
    {
        _aprsIsActivityLit = true;
        AprsIsBrush = AprsIsActivityBrush;
        _aprsIsPulseTimer.Stop();
        _aprsIsPulseTimer.Start();
    }

    partial void OnRxLitChanged(bool value)
    {
        if (!value)
            RxBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#6B7280"));
    }

    private static Avalonia.Media.IBrush BrushForAprsIsState(ConnectionState state) => state switch
    {
        ConnectionState.Connected => AprsIsConnectedBrush,
        ConnectionState.Connecting => AprsIsConnectingBrush,
        _ => AprsIsDisconnectedBrush
    };

    private static Avalonia.Media.IBrush BrushForTncState(ConnectionState state) => state switch
    {
        ConnectionState.Connected => TncConnectedBrush,
        ConnectionState.Connecting => TncConnectingBrush,
        _ => TncDisconnectedBrush
    };

    partial void OnOnlyShowDirectPacketsChanged(bool value)
    {
        if (_services.Settings.Current.OnlyShowDirectPackets != value)
        {
            _services.Settings.Current.OnlyShowDirectPackets = value;
            _services.Settings.Save();
        }

        RebuildTree();
    }

    /// <summary>
    /// Direct-only filter: keep HeardDirect RX and local TX; hide digipeated-only heard traffic.
    /// </summary>
    public static bool PassesDirectPacketFilter(bool onlyShowDirect, bool isOutgoing, bool heardDirect) =>
        !onlyShowDirect || isOutgoing || heardDirect;

    partial void OnSelectedNodeChanged(TreeNodeViewModel? value)
    {
        CanReply = false;
        ReplyCallsign = null;

        if (value?.Payload is AprsMessage msg)
        {
            DetailTitle = $"{msg.FromCallsign} → {msg.ToCallsign}  ({msg.TimestampDisplay})";
            SetStructuredDetail(
                AprsPacketDetail.BuildMessageFields(msg),
                AprsPacketDetail.BuildMessageRaw(msg));
            var myCall = _services.Settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant();
            if (!string.IsNullOrEmpty(myCall) &&
                string.Equals(msg.ToCallsign, myCall, StringComparison.OrdinalIgnoreCase) &&
                !msg.IsOutgoing)
            {
                CanReply = true;
                ReplyCallsign = msg.FromCallsign;
            }
        }
        else if (value?.Payload is AprsBeacon beacon)
        {
            DetailTitle = $"{beacon.Callsign}  ({beacon.TimestampDisplay})";
            SetStructuredDetail(
                AprsPacketDetail.BuildBeaconFields(beacon),
                AprsPacketDetail.BuildBeaconRaw(beacon));
            SetDetailSymbol(beacon);
            CanReply = true;
            ReplyCallsign = beacon.Callsign;
        }
        else if (value is { NodeKind: "thread" or "direct" or "outbox-call" })
        {
            ClearStructuredDetail();
            DetailTitle = value.Title;
            DetailBody = value.Detail ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(value.Callsign))
            {
                CanReply = true;
                ReplyCallsign = value.Callsign;
            }
        }
        else
        {
            ClearStructuredDetail();
            DetailTitle = value?.Title ?? "Select a conversation, message, or beacon";
            DetailBody = value?.Detail ?? string.Empty;
        }
    }

    private void SetStructuredDetail(IReadOnlyList<DetailField> fields, string raw)
    {
        DetailFields.Clear();
        foreach (var f in fields)
            DetailFields.Add(f);
        DetailRaw = raw;
        DetailBody = string.Empty;
        HasStructuredDetail = true;
        ClearDetailSymbol();
    }

    private void SetDetailSymbol(AprsBeacon beacon)
    {
        if (AprsPacketDetail.TryGetBeaconSymbol(beacon, out var table, out var code, out var caption))
        {
            DetailSymbolImage = AprsSymbolCatalog.GetIcon(table, code);
            DetailSymbolCaption = caption;
        }
        else
            ClearDetailSymbol();
    }

    private void ClearDetailSymbol()
    {
        DetailSymbolImage = null;
        DetailSymbolCaption = string.Empty;
    }

    private void ClearStructuredDetail()
    {
        DetailFields.Clear();
        DetailRaw = string.Empty;
        HasStructuredDetail = false;
        ClearDetailSymbol();
    }

    [RelayCommand]
    private async Task ToggleAprsIsAsync()
    {
        if (_services.AprsIs.State is ConnectionState.Connected or ConnectionState.Connecting)
        {
            _services.AprsIs.SetEnabled(false);
            await _services.AprsIs.DisconnectAsync();
        }
        else
        {
            _services.AprsIs.SetEnabled(true);
            await _services.AprsIs.ConnectAsync();
        }
        RefreshConnectionStatus();
    }

    [RelayCommand]
    private async Task ToggleTncAsync()
    {
        if (_services.Tnc.State is ConnectionState.Connected or ConnectionState.Connecting)
        {
            _services.Tnc.SetEnabled(false);
            await _services.Tnc.DisconnectAsync();
            ApplyConnectionStatus();
            return;
        }

        // Paint yellow Connecting synchronously on the click — before any await/TCP/serial work.
        _services.Tnc.SetEnabled(true);
        _services.Tnc.BeginConnecting();
        ApplyConnectionStatus();

        await _services.Tnc.ConnectAsync();
        ApplyConnectionStatus();
    }

    [RelayCommand]
    private async Task SendBeaconAsync()
    {
        try
        {
            await _services.Messages.SendBeaconAsync();
        }
        catch (Exception ex)
        {
            ClearStructuredDetail();
            DetailTitle = "Beacon failed";
            DetailBody = ex.Message;
        }
    }

    /// <summary>
    /// Delete the selected tree entry. Callsign / thread nodes remove all child messages or beacons.
    /// Root section headers (Direct Inbox / Messages / Beacons / Outbox) are not deletable.
    /// </summary>
    [RelayCommand]
    private void DeleteSelected()
    {
        var node = SelectedNode;
        if (node is null || node.NodeKind == "group")
            return;

        var deleted = false;
        switch (node.NodeKind)
        {
            case "message" when node.Payload is AprsMessage msg:
                deleted = _services.Messages.DeleteMessage(msg);
                break;
            case "beacon" when node.Payload is AprsBeacon beacon:
                deleted = _services.Messages.DeleteBeacon(beacon);
                break;
            case "direct" when !string.IsNullOrWhiteSpace(node.Callsign):
                deleted = _services.Messages.DeleteDirectConversation(node.Callsign!) > 0;
                break;
            case "thread":
                deleted = _services.Messages.DeleteThread(node.Title) > 0;
                break;
            case "outbox-call" when !string.IsNullOrWhiteSpace(node.Callsign):
                deleted = _services.Messages.DeleteOutboxForCallsign(node.Callsign!) > 0;
                break;
            case "beacon-call" when !string.IsNullOrWhiteSpace(node.Callsign):
                deleted = _services.Messages.DeleteBeaconsForCallsign(node.Callsign!) > 0;
                break;
        }

        if (!deleted)
            return;

        SelectedNode = null;
        DetailTitle = "Select a conversation, message, or beacon";
        DetailBody = string.Empty;
        ClearStructuredDetail();
        CanReply = false;
        ReplyCallsign = null;
    }

    [RelayCommand]
    private void JumpHistoryToBottom()
    {
        HistoryFollowTail = true;
        HistoryUpdated?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task OpenSendMessageAsync(Window? owner)
    {
        await ShowSendMessageAsync(owner, prefillTo: null);
    }

    [RelayCommand]
    private async Task ReplyAsync(Window? owner)
    {
        await ShowSendMessageAsync(owner, ReplyCallsign);
    }

    [RelayCommand]
    private async Task OpenMessageForCallsignAsync(Window? owner)
    {
        var call = SelectedNode?.Callsign ?? ReplyCallsign;
        await ShowSendMessageAsync(owner, call);
    }

    [RelayCommand]
    private async Task OpenCleanupAsync(Window? owner)
    {
        var vm = new CleanupViewModel(_services.Messages);
        var win = new CleanupWindow { DataContext = vm };
        if (owner is not null)
            await win.ShowDialog(owner);
        else
            win.Show();
    }

    [RelayCommand]
    private async Task OpenAprsConfigAsync(Window? owner)
    {
        var vm = new AprsConfigViewModel(_services.Settings);
        var win = new AprsConfigWindow { DataContext = vm };
        if (owner is not null)
            await win.ShowDialog(owner);
        else
            win.Show();
        RebuildTree();
    }

    [RelayCommand]
    private async Task OpenTncConfigAsync(Window? owner)
    {
        var vm = new TncConfigViewModel(_services.Settings);
        var win = new TncConfigWindow { DataContext = vm };
        if (owner is not null)
            await win.ShowDialog(owner);
        else
            win.Show();

        // Reconnect with new settings if auto-reconnect is on.
        if (_services.Settings.Current.Tnc.AutoReconnect && _services.Tnc.IsEnabled)
        {
            _services.Tnc.BeginConnecting();
            ApplyConnectionStatus();
            _ = _services.Tnc.ConnectAsync();
        }
    }

    [RelayCommand]
    private async Task OpenAprsIsConfigAsync(Window? owner)
    {
        var vm = new AprsIsConfigViewModel(_services.Settings);
        var win = new AprsIsConfigWindow { DataContext = vm };

        // Cancel / close without OK must not reconnect. Non-modal Show() cannot wait for a result.
        bool accepted = false;
        if (owner is not null)
            accepted = await win.ShowDialog<bool>(owner);
        else
            win.Show();

        if (!accepted || !vm.ConnectionSettingsChanged)
            return;

        if (_services.Settings.Current.AprsIs.ConnectAutomatically && _services.AprsIs.IsEnabled)
            _ = _services.AprsIs.ConnectAsync();
        else
            _ = _services.AprsIs.DisconnectAsync();
    }

    private async Task ShowSendMessageAsync(Window? owner, string? prefillTo)
    {
        var vm = new SendMessageViewModel(_services.Settings, _services.Messages, prefillTo);
        var win = new SendMessageWindow { DataContext = vm };
        if (owner is not null)
            await win.ShowDialog(owner);
        else
            win.Show();
    }

    private void RefreshConnectionStatus()
    {
        // Prefer immediate update when already on the UI thread (e.g. stoplight click).
        if (Dispatcher.UIThread.CheckAccess())
            ApplyConnectionStatus();
        else
            Dispatcher.UIThread.Post(ApplyConnectionStatus);
    }

    private void ApplyConnectionStatus()
    {
        AprsIsState = _services.AprsIs.State;
        AprsIsStatusText = _services.AprsIs.StatusText;
        if (!_aprsIsActivityLit)
            AprsIsBrush = BrushForAprsIsState(AprsIsState);
        TncState = _services.Tnc.State;
        TncStatusText = _services.Tnc.StatusText;
        TncBrush = BrushForTncState(TncState);
    }

    private void UpsertTrafficItem(object item)
    {
        switch (item)
        {
            case AprsMessage message:
                UpsertMessage(message);
                break;
            case AprsBeacon beacon:
                UpsertBeacon(beacon);
                break;
        }
    }

    private void RemoveTrafficItem(object item)
    {
        switch (item)
        {
            case AprsMessage message:
                RemoveMessageNode(message);
                break;
            case AprsBeacon beacon:
                RemoveBeaconNode(beacon);
                break;
        }
    }

    private void UpsertMessage(AprsMessage message)
    {
        var myCall = _services.Settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant() ?? string.Empty;
        var onlyDirect = OnlyShowDirectPackets;
        if (!PassesDirectPacketFilter(onlyDirect, message.IsOutgoing, message.HeardDirect))
            return;

        var msgKey = MessageKey(message);
        var emphasize = !message.IsOutgoing && message.HeardDirect;

        // Direct Inbox
        if (!string.IsNullOrEmpty(myCall) &&
            (string.Equals(message.ToCallsign, myCall, StringComparison.OrdinalIgnoreCase) ||
             (message.IsOutgoing && string.Equals(message.FromCallsign, myCall, StringComparison.OrdinalIgnoreCase))))
        {
            var other = string.Equals(message.ToCallsign, myCall, StringComparison.OrdinalIgnoreCase)
                ? message.FromCallsign.ToUpperInvariant()
                : message.ToCallsign.ToUpperInvariant();
            var parent = GetOrCreateGroupNode(
                _directInbox,
                $"direct|{other}",
                other,
                "direct",
                other,
                defaultExpanded: true);
            if (parent.Children.Any(c => c.StableKey == msgKey))
                return;
            parent.Children.Add(new TreeNodeViewModel
            {
                Title = $"{message.TimestampDisplay}  {(message.IsOutgoing ? "You" : message.FromCallsign)}: {Truncate(message.Body, 40)}",
                NodeKind = "message",
                Callsign = other,
                StableKey = msgKey,
                Payload = message,
                EmphasizeDirect = emphasize,
                IsExpanded = false
            });
            if (emphasize)
                parent.EmphasizeDirect = true;
            RefreshMessageGroupDetail(parent);
        }
        else
        {
            // Overheard Messages
            var thread = AprsMessage.ThreadKey(message.FromCallsign, message.ToCallsign);
            var parent = GetOrCreateGroupNode(
                _messagesRoot,
                $"thread|{thread}",
                thread,
                "thread",
                callsign: null,
                defaultExpanded: false);
            if (parent.Children.Any(c => c.StableKey == msgKey))
                return;
            parent.Children.Add(new TreeNodeViewModel
            {
                Title = $"{message.TimestampDisplay}  {message.FromCallsign} → {message.ToCallsign}: {Truncate(message.Body, 40)}",
                NodeKind = "message",
                StableKey = msgKey,
                Payload = message,
                EmphasizeDirect = emphasize,
                IsExpanded = false
            });
            if (emphasize)
                parent.EmphasizeDirect = true;
            RefreshMessageGroupDetail(parent);
        }

        if (message.IsOutgoing)
        {
            var to = message.ToCallsign.ToUpperInvariant();
            var parent = GetOrCreateGroupNode(
                _outboxRoot,
                $"outbox-call|{to}",
                to,
                "outbox-call",
                to,
                defaultExpanded: false);
            if (!parent.Children.Any(c => c.StableKey == msgKey))
            {
                parent.Children.Add(new TreeNodeViewModel
                {
                    Title = $"{message.TimestampDisplay}  {Truncate(message.Body, 48)}",
                    NodeKind = "message",
                    Callsign = to,
                    StableKey = msgKey,
                    Payload = message,
                    IsExpanded = false
                });
                RefreshMessageGroupDetail(parent);
            }
        }
    }

    private void UpsertBeacon(AprsBeacon beacon)
    {
        if (!PassesDirectPacketFilter(OnlyShowDirectPackets, beacon.IsOutgoing, beacon.HeardDirect))
            return;

        var call = beacon.Callsign.ToUpperInvariant();
        var parent = GetOrCreateGroupNode(
            _beaconsRoot,
            $"beacon-call|{call}",
            call,
            "beacon-call",
            call,
            defaultExpanded: false);
        var beaconKey = BeaconKey(beacon);
        if (parent.Children.Any(c => c.StableKey == beaconKey))
            return;

        var emphasize = !beacon.IsOutgoing && beacon.HeardDirect;
        parent.Children.Add(new TreeNodeViewModel
        {
            Title = $"{beacon.TimestampDisplay}  {Truncate(beacon.Comment ?? "", 48)}",
            NodeKind = "beacon",
            Callsign = beacon.Callsign,
            StableKey = beaconKey,
            Payload = beacon,
            EmphasizeDirect = emphasize,
            IsExpanded = false
        });
        if (emphasize)
            parent.EmphasizeDirect = true;
    }

    private void RemoveMessageNode(AprsMessage message)
    {
        var key = MessageKey(message);
        RemoveLeafByKey(_directInbox, key);
        RemoveLeafByKey(_messagesRoot, key);
        RemoveLeafByKey(_outboxRoot, key);
    }

    private void RemoveBeaconNode(AprsBeacon beacon)
    {
        RemoveLeafByKey(_beaconsRoot, BeaconKey(beacon));
    }

    private static void RemoveLeafByKey(TreeNodeViewModel root, string leafKey)
    {
        for (var i = root.Children.Count - 1; i >= 0; i--)
        {
            var group = root.Children[i];
            var leaf = group.Children.FirstOrDefault(c => c.StableKey == leafKey);
            if (leaf is null)
                continue;
            group.Children.Remove(leaf);
            if (group.Children.Count == 0)
                root.Children.RemoveAt(i);
            else
            {
                group.EmphasizeDirect = group.Children.Any(c => c.EmphasizeDirect);
                if (group.NodeKind is "direct" or "thread" or "outbox-call")
                    RefreshMessageGroupDetail(group);
            }
            return;
        }
    }

    private TreeNodeViewModel GetOrCreateGroupNode(
        TreeNodeViewModel root,
        string stableKey,
        string title,
        string nodeKind,
        string? callsign,
        bool defaultExpanded)
    {
        var existing = root.Children.FirstOrDefault(c => c.StableKey == stableKey);
        if (existing is not null)
            return existing;

        var node = new TreeNodeViewModel
        {
            Title = title,
            NodeKind = nodeKind,
            Callsign = callsign,
            StableKey = stableKey,
            IsExpanded = defaultExpanded
        };

        // Keep callsign/thread groups alphabetically ordered without rebuilding the whole tree.
        var insertAt = 0;
        while (insertAt < root.Children.Count &&
               string.Compare(root.Children[insertAt].Title, title, StringComparison.OrdinalIgnoreCase) < 0)
        {
            insertAt++;
        }

        root.Children.Insert(insertAt, node);
        return node;
    }

    private static void RefreshMessageGroupDetail(TreeNodeViewModel parent)
    {
        var msgs = parent.Children
            .Select(c => c.Payload)
            .OfType<AprsMessage>()
            .OrderBy(m => m.TimestampUtc);
        parent.Detail = BuildThreadDetail(msgs);
    }

    private void RebuildTree()
    {
        var expansion = CaptureExpansionState(RootNodes);
        var selectedKey = SelectedNode?.StableKey;

        var myCall = _services.Settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant() ?? string.Empty;

        _directInbox.Children.Clear();
        _messagesRoot.Children.Clear();
        _beaconsRoot.Children.Clear();
        _outboxRoot.Children.Clear();

        // Keep section roots expanded/collapsed as the user left them.
        _directInbox.IsExpanded = expansion.GetValueOrDefault(_directInbox.StableKey, true);
        _messagesRoot.IsExpanded = expansion.GetValueOrDefault(_messagesRoot.StableKey, true);
        _beaconsRoot.IsExpanded = expansion.GetValueOrDefault(_beaconsRoot.StableKey, true);
        _outboxRoot.IsExpanded = expansion.GetValueOrDefault(_outboxRoot.StableKey, true);

        var onlyDirect = OnlyShowDirectPackets;

        var direct = _services.Messages.Messages
            .Where(m => !string.IsNullOrEmpty(myCall) &&
                        (string.Equals(m.ToCallsign, myCall, StringComparison.OrdinalIgnoreCase) ||
                         (m.IsOutgoing && string.Equals(m.FromCallsign, myCall, StringComparison.OrdinalIgnoreCase))))
            .Where(m => PassesDirectPacketFilter(onlyDirect, m.IsOutgoing, m.HeardDirect))
            .GroupBy(m =>
            {
                if (string.Equals(m.ToCallsign, myCall, StringComparison.OrdinalIgnoreCase))
                    return m.FromCallsign.ToUpperInvariant();
                return m.ToCallsign.ToUpperInvariant();
            })
            .OrderBy(g => g.Key);

        foreach (var group in direct)
        {
            var ordered = group.OrderBy(m => m.TimestampUtc).ToList();
            if (ordered.Count == 0)
                continue;
            var key = $"direct|{group.Key}";
            var node = new TreeNodeViewModel
            {
                Title = group.Key,
                NodeKind = "direct",
                Callsign = group.Key,
                StableKey = key,
                IsExpanded = expansion.GetValueOrDefault(key, true),
                Detail = BuildThreadDetail(ordered),
                EmphasizeDirect = ordered.Any(m => !m.IsOutgoing && m.HeardDirect)
            };
            foreach (var msg in ordered)
            {
                var msgKey = MessageKey(msg);
                node.Children.Add(new TreeNodeViewModel
                {
                    Title = $"{msg.TimestampDisplay}  {(msg.IsOutgoing ? "You" : msg.FromCallsign)}: {Truncate(msg.Body, 40)}",
                    NodeKind = "message",
                    Callsign = group.Key,
                    StableKey = msgKey,
                    Payload = msg,
                    EmphasizeDirect = !msg.IsOutgoing && msg.HeardDirect,
                    IsExpanded = expansion.GetValueOrDefault(msgKey, false)
                });
            }
            _directInbox.Children.Add(node);
        }

        var overheard = _services.Messages.Messages
            .Where(m => string.IsNullOrEmpty(myCall) ||
                        (!string.Equals(m.ToCallsign, myCall, StringComparison.OrdinalIgnoreCase) &&
                         !(m.IsOutgoing && string.Equals(m.FromCallsign, myCall, StringComparison.OrdinalIgnoreCase))))
            .Where(m => PassesDirectPacketFilter(onlyDirect, m.IsOutgoing, m.HeardDirect))
            .GroupBy(m => AprsMessage.ThreadKey(m.FromCallsign, m.ToCallsign))
            .OrderBy(g => g.Key);

        foreach (var group in overheard)
        {
            var ordered = group.OrderBy(m => m.TimestampUtc).ToList();
            if (ordered.Count == 0)
                continue;
            var key = $"thread|{group.Key}";
            var node = new TreeNodeViewModel
            {
                Title = group.Key,
                NodeKind = "thread",
                StableKey = key,
                IsExpanded = expansion.GetValueOrDefault(key, false),
                Detail = BuildThreadDetail(ordered),
                EmphasizeDirect = ordered.Any(m => !m.IsOutgoing && m.HeardDirect)
            };
            foreach (var msg in ordered)
            {
                var msgKey = MessageKey(msg);
                node.Children.Add(new TreeNodeViewModel
                {
                    Title = $"{msg.TimestampDisplay}  {msg.FromCallsign} → {msg.ToCallsign}: {Truncate(msg.Body, 40)}",
                    NodeKind = "message",
                    StableKey = msgKey,
                    Payload = msg,
                    EmphasizeDirect = !msg.IsOutgoing && msg.HeardDirect,
                    IsExpanded = expansion.GetValueOrDefault(msgKey, false)
                });
            }
            _messagesRoot.Children.Add(node);
        }

        foreach (var beaconGroup in _services.Messages.Beacons
                     .Where(b => PassesDirectPacketFilter(onlyDirect, b.IsOutgoing, b.HeardDirect))
                     .GroupBy(b => b.Callsign.ToUpperInvariant())
                     .OrderBy(g => g.Key))
        {
            var ordered = beaconGroup.OrderBy(b => b.TimestampUtc).ToList();
            if (ordered.Count == 0)
                continue;
            var key = $"beacon-call|{beaconGroup.Key}";
            var node = new TreeNodeViewModel
            {
                Title = beaconGroup.Key,
                NodeKind = "beacon-call",
                Callsign = beaconGroup.Key,
                StableKey = key,
                IsExpanded = expansion.GetValueOrDefault(key, false),
                EmphasizeDirect = ordered.Any(b => !b.IsOutgoing && b.HeardDirect)
            };
            foreach (var beacon in ordered)
            {
                var beaconKey = BeaconKey(beacon);
                node.Children.Add(new TreeNodeViewModel
                {
                    Title = $"{beacon.TimestampDisplay}  {Truncate(beacon.Comment ?? "", 48)}",
                    NodeKind = "beacon",
                    Callsign = beacon.Callsign,
                    StableKey = beaconKey,
                    Payload = beacon,
                    EmphasizeDirect = !beacon.IsOutgoing && beacon.HeardDirect,
                    IsExpanded = expansion.GetValueOrDefault(beaconKey, false)
                });
            }
            _beaconsRoot.Children.Add(node);
        }

        var outbox = _services.Messages.Messages
            .Where(m => m.IsOutgoing)
            .GroupBy(m => m.ToCallsign.ToUpperInvariant())
            .OrderBy(g => g.Key);

        foreach (var group in outbox)
        {
            var ordered = group.OrderBy(m => m.TimestampUtc).ToList();
            var key = $"outbox-call|{group.Key}";
            var node = new TreeNodeViewModel
            {
                Title = group.Key,
                NodeKind = "outbox-call",
                Callsign = group.Key,
                StableKey = key,
                IsExpanded = expansion.GetValueOrDefault(key, false),
                Detail = BuildThreadDetail(ordered)
            };
            foreach (var msg in ordered)
            {
                var msgKey = MessageKey(msg);
                node.Children.Add(new TreeNodeViewModel
                {
                    Title = $"{msg.TimestampDisplay}  {Truncate(msg.Body, 48)}",
                    NodeKind = "message",
                    Callsign = group.Key,
                    StableKey = msgKey,
                    Payload = msg,
                    IsExpanded = expansion.GetValueOrDefault(msgKey, false)
                });
            }
            _outboxRoot.Children.Add(node);
        }

        SelectedNode = string.IsNullOrEmpty(selectedKey)
            ? null
            : FindNodeByKey(RootNodes, selectedKey);
    }

    private static Dictionary<string, bool> CaptureExpansionState(IEnumerable<TreeNodeViewModel> roots)
    {
        var map = new Dictionary<string, bool>(StringComparer.Ordinal);
        void Walk(TreeNodeViewModel node)
        {
            if (!string.IsNullOrEmpty(node.StableKey))
                map[node.StableKey] = node.IsExpanded;
            foreach (var child in node.Children)
                Walk(child);
        }

        foreach (var root in roots)
            Walk(root);
        return map;
    }

    private static TreeNodeViewModel? FindNodeByKey(IEnumerable<TreeNodeViewModel> roots, string key)
    {
        foreach (var root in roots)
        {
            var found = FindNodeByKey(root, key);
            if (found is not null)
                return found;
        }
        return null;
    }

    private static TreeNodeViewModel? FindNodeByKey(TreeNodeViewModel node, string key)
    {
        if (string.Equals(node.StableKey, key, StringComparison.Ordinal))
            return node;
        foreach (var child in node.Children)
        {
            var found = FindNodeByKey(child, key);
            if (found is not null)
                return found;
        }
        return null;
    }

    private static string MessageKey(AprsMessage msg) =>
        $"message|{msg.TimestampUtc:o}|{msg.FromCallsign}|{msg.ToCallsign}|{msg.MessageId}|{msg.IsOutgoing}|{msg.Body}";

    private static string BeaconKey(AprsBeacon beacon) =>
        $"beacon|{beacon.TimestampUtc:o}|{beacon.Callsign}|{beacon.Comment}|{beacon.IsOutgoing}";

    private static string BuildThreadDetail(IEnumerable<AprsMessage> messages)
    {
        var sb = new StringBuilder();
        foreach (var msg in messages)
        {
            sb.AppendLine($"[{msg.TimestampDisplay}] {msg.FromCallsign} → {msg.ToCallsign}");
            sb.AppendLine(msg.Body);
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    private static string BuildBeaconDetail(AprsBeacon beacon)
    {
        var sb = new StringBuilder();
        sb.AppendLine(beacon.Summary);
        if (!string.IsNullOrWhiteSpace(beacon.Location) &&
            (beacon.Comment is null ||
             !beacon.Comment.Contains(beacon.Location, StringComparison.OrdinalIgnoreCase)))
        {
            sb.AppendLine($"Location: {beacon.Location}");
        }

        if (!string.IsNullOrWhiteSpace(beacon.Path))
            sb.AppendLine($"Path: {beacon.Path}");

        return sb.ToString().TrimEnd();
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..(max - 1)] + "…";

    private void SeedDemoTraffic()
    {
        // Demo RF traffic so the messaging-first UI is visible without a live TNC.
        var my = _services.Settings.Current.Aprs.Callsign;
        if (string.IsNullOrWhiteSpace(my))
        {
            // Leave empty until user configures; seed overheard + sample direct with placeholder.
            my = "N0CALL";
        }

        // Direct RF (empty digi path) → callsign renders bold in the tree.
        _services.Messages.IngestRfMessage(new AprsMessage
        {
            FromCallsign = "W1AW",
            ToCallsign = my.ToUpperInvariant(),
            Body = "Welcome to CozmoAPRS — RF-only messaging scaffold.",
            IsOutgoing = false,
            HeardDirect = true,
            DigipeaterPath = string.Empty,
            TimestampUtc = UtcTimestamp.Now.AddMinutes(-12)
        });

        // Digipeated / via path → normal weight unless a direct frame is also present.
        _services.Messages.IngestRfMessage(new AprsMessage
        {
            FromCallsign = "RS0ISS",
            ToCallsign = "CQ",
            Body = "ARISS beacon traffic sample",
            IsOutgoing = false,
            HeardDirect = false,
            DigipeaterPath = "ARISS,SGATE",
            TimestampUtc = UtcTimestamp.Now.AddMinutes(-8)
        });

        _services.Messages.IngestRfMessage(new AprsMessage
        {
            FromCallsign = "DP0SNX",
            ToCallsign = "RS0ISS",
            Body = "Heard you on the pass",
            IsOutgoing = false,
            HeardDirect = false,
            DigipeaterPath = "WIDE1-1*",
            TimestampUtc = UtcTimestamp.Now.AddMinutes(-7)
        });

        _services.Messages.IngestRfBeacon(new AprsBeacon
        {
            Callsign = "RS0ISS",
            Comment = "ARISS",
            Location = "4903.50N/07201.75Wd",
            Path = "ARISS,SGATE",
            IsOutgoing = false,
            HeardDirect = false,
            TimestampUtc = UtcTimestamp.Now.AddMinutes(-5)
        });
    }
}
