using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CozmoAPRS.Models;
using CozmoAPRS.Models.Settings;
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
    private TrafficListItemViewModel? _selectedTrafficItem;

    /// <summary>Rows for the selected callsign / thread / beacon folder (above detail).</summary>
    public ObservableCollection<TrafficListItemViewModel> TrafficListItems { get; } = [];

    public bool HasTrafficList => TrafficListItems.Count > 0;

    public bool HasNoTrafficList => !HasTrafficList;

    private List<TrafficListItemViewModel> _trafficListSource = [];
    private string _trafficSortColumn = "Time";
    private bool _trafficSortAscending;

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
    private readonly TreeNodeViewModel _cqRoot;
    private readonly TreeNodeViewModel _beaconsRoot;
    private readonly TreeNodeViewModel _outboxRoot;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _rxPulseTimer;
    private readonly DispatcherTimer _aprsIsPulseTimer;
    private bool _aprsIsActivityLit;

    /// <summary>StableKeys with unread inbound messages (survives incremental upsert / rebuild).</summary>
    private readonly HashSet<string> _unreadKeys = new(StringComparer.Ordinal);

    /// <summary>Last selected callsign/thread StableKey — used so rebuild restore does not clear unread.</summary>
    private string? _lastSelectedStableKey;

    public MainViewModel() : this(new AppServices())
    {
    }

    public MainViewModel(AppServices services)
    {
        _services = services;

        _directInbox = new TreeNodeViewModel { Title = "Inbox", NodeKind = "group", IsExpanded = true, StableKey = "group|Inbox" };
        // Selectable leaf root: all To=CQ traffic lives here (not under a callsign "CQ" child).
        _cqRoot = new TreeNodeViewModel { Title = "CQ", NodeKind = "cq", IsExpanded = false, StableKey = "cq", Callsign = "CQ" };
        _messagesRoot = new TreeNodeViewModel { Title = "Messages", NodeKind = "group", IsExpanded = true, StableKey = "group|Messages" };
        _beaconsRoot = new TreeNodeViewModel { Title = "Beacons", NodeKind = "group", IsExpanded = true, StableKey = "group|Beacons" };
        _outboxRoot = new TreeNodeViewModel { Title = "Outbox", NodeKind = "group", IsExpanded = true, StableKey = "group|Outbox" };

        RootNodes.Add(_directInbox);
        RootNodes.Add(_cqRoot);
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
        {
            // Station deletes run on the UI thread — rebuild immediately so the node vanishes.
            if (Dispatcher.UIThread.CheckAccess())
                RebuildTree();
            else
                Dispatcher.UIThread.Post(RebuildTree);
        };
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
        // After seed/reload: beep only for live Direct Inbox arrivals (not demo/disk rebuild).
        _inboundBeepEnabled = true;
        _ = _services.StartAsync();
    }

    /// <summary>When false, suppress Direct Inbox beep (startup seed / before UI ready).</summary>
    private bool _inboundBeepEnabled;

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

    /// <summary>
    /// Inbox conversation filter: same as direct-only, but always keep <c>ack</c>/<c>rej</c>
    /// so a Sent ✓ is never orphaned without its matching ACK row (visibility of those rows
    /// is controlled separately by <see cref="PassesAckVisibilityFilter"/>).
    /// </summary>
    public static bool PassesInboxConversationFilter(bool onlyShowDirect, AprsMessage m) =>
        PassesDirectPacketFilter(onlyShowDirect, m.IsOutgoing, m.HeardDirect) ||
        AprsCodec.IsAckOrRejectBody(m.Body);

    /// <summary>
    /// When <paramref name="showAckMessages"/> is false, hide <c>ack</c>/<c>rej</c> rows from
    /// Inbox/Outbox grids. Store + Digipeated/Acknowledged checkmarks are unaffected.
    /// </summary>
    public static bool PassesAckVisibilityFilter(bool showAckMessages, AprsMessage m) =>
        showAckMessages || !AprsCodec.IsAckOrRejectBody(m.Body);

    partial void OnSelectedNodeChanged(TreeNodeViewModel? value)
    {
        CanReply = false;
        ReplyCallsign = null;
        _suppressTrafficSelection = true;
        try
        {
            // Clear unread only when navigating TO this node from a different entry
            // (or from none). Same StableKey after rebuild must keep the bullet if a
            // new msg arrived while this callsign was already selected.
            var previousKey = _lastSelectedStableKey;
            var nextKey = value?.StableKey;
            _lastSelectedStableKey = nextKey;
            if (!string.IsNullOrEmpty(nextKey) &&
                !string.Equals(previousKey, nextKey, StringComparison.Ordinal))
            {
                ClearUnread(nextKey);
            }

            if (value is { NodeKind: "direct" or "thread" or "outbox-call" or "beacon-call" or "cq" })
            {
                DetailTitle = value.Title;
                LoadTrafficListForNode(value);
                if (value.NodeKind == "cq")
                {
                    // CQ section is broadcast traffic — use Send CQ (F2), not Reply.
                    CanReply = false;
                    ReplyCallsign = null;
                }
                else if (value.NodeKind == "thread")
                {
                    var threadKey = value.Callsign ?? ThreadKeyFromStable(value.StableKey);
                    var parts = threadKey.Split('&', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length > 0)
                    {
                        CanReply = true;
                        ReplyCallsign = parts[0];
                    }
                }
                else if (!string.IsNullOrWhiteSpace(value.Callsign))
                {
                    CanReply = true;
                    ReplyCallsign = value.Callsign;
                }

                return;
            }

            ClearTrafficList();
            ClearStructuredDetail();
            DetailTitle = value?.Title ?? "Select a conversation, message, or beacon";
            DetailBody = value?.Detail ?? string.Empty;
        }
        finally
        {
            _suppressTrafficSelection = false;
        }
    }

    partial void OnSelectedTrafficItemChanged(TrafficListItemViewModel? value)
    {
        if (_suppressTrafficSelection)
            return;
        ShowTrafficItemDetails(value);
    }

    private bool _suppressTrafficSelection;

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
        if (AprsPacketDetail.TryGetBeaconSymbol(beacon, out var table, out var code, out _))
            DetailSymbolImage = AprsSymbolCatalog.GetIcon(table, code);
        else
            ClearDetailSymbol();
    }

    private void ClearDetailSymbol()
    {
        DetailSymbolImage = null;
    }

    private void ClearStructuredDetail()
    {
        DetailFields.Clear();
        DetailRaw = string.Empty;
        HasStructuredDetail = false;
        ClearDetailSymbol();
    }

    private void ClearTrafficList()
    {
        _trafficListSource = [];
        TrafficListItems.Clear();
        SelectedTrafficItem = null;
        OnPropertyChanged(nameof(HasTrafficList));
        OnPropertyChanged(nameof(HasNoTrafficList));
    }

    private void LoadTrafficListForNode(TreeNodeViewModel node)
    {
        var rows = CollectTrafficRows(node);
        _trafficListSource = rows;
        _trafficSortColumn = "Time";
        _trafficSortAscending = false; // newest first
        ApplyTrafficSort(selectNewest: true);
    }

    private List<TrafficListItemViewModel> CollectTrafficRows(TreeNodeViewModel node)
    {
        var myCall = _services.Settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant() ?? string.Empty;
        var onlyDirect = OnlyShowDirectPackets;
        var showAcks = _services.Settings.Current.Aprs.ShowAckMessagesInTraffic;
        return node.NodeKind switch
        {
            "direct" when !string.IsNullOrWhiteSpace(node.Callsign) =>
                _services.Messages.Messages
                    .Where(m => IsDirectConversationMessage(m, myCall, node.Callsign!))
                    .Where(m => PassesInboxConversationFilter(onlyDirect, m))
                    .Where(m => PassesAckVisibilityFilter(showAcks, m))
                    .Select(TrafficListItemViewModel.FromMessage)
                    .ToList(),
            "thread" =>
                _services.Messages.Messages
                    .Where(m => !m.IsOutgoing &&
                                !IsCqMessage(m) &&
                                !InvolvesOwnCallsign(m, myCall) &&
                                string.Equals(
                                    AprsMessage.ThreadKey(m.FromCallsign, m.ToCallsign),
                                    node.Callsign ?? ThreadKeyFromStable(node.StableKey),
                                    StringComparison.OrdinalIgnoreCase))
                    .Where(m => PassesDirectPacketFilter(onlyDirect, m.IsOutgoing, m.HeardDirect))
                    .Select(TrafficListItemViewModel.FromMessage)
                    .ToList(),
            "outbox-call" when !string.IsNullOrWhiteSpace(node.Callsign) =>
                _services.Messages.Messages
                    .Where(m => m.IsOutgoing &&
                                !IsCqMessage(m) &&
                                string.Equals(m.ToCallsign, node.Callsign, StringComparison.OrdinalIgnoreCase))
                    .Where(m => PassesAckVisibilityFilter(showAcks, m))
                    .Select(TrafficListItemViewModel.FromMessage)
                    .ToList(),
            "cq" =>
                CollectCqTrafficRows(onlyDirect),
            "beacon-call" when !string.IsNullOrWhiteSpace(node.Callsign) =>
                _services.Messages.Beacons
                    .Where(b => string.Equals(b.Callsign, node.Callsign, StringComparison.OrdinalIgnoreCase))
                    .Where(b => PassesDirectPacketFilter(onlyDirect, b.IsOutgoing, b.HeardDirect))
                    .Select(TrafficListItemViewModel.FromBeacon)
                    .ToList(),
            _ => []
        };
    }

    /// <summary>True when the APRS message is addressed to the CQ broadcast addressee.</summary>
    public static bool IsCqMessage(AprsMessage m) =>
        string.Equals(m.ToCallsign, "CQ", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when a beacon's comment/body text contains <c>CQ</c> — also listed under the CQ tree
    /// (in addition to Beacons).
    /// </summary>
    public static bool IsCqBeacon(AprsBeacon beacon) =>
        beacon.MentionsCq ||
        TextContainsCq(AprsPacketDetail.ExtractBeaconComment(beacon));

    /// <summary>Case-insensitive substring match for <c>CQ</c> in free text.</summary>
    public static bool TextContainsCq(string? text) =>
        !string.IsNullOrWhiteSpace(text) &&
        text.Contains("CQ", StringComparison.OrdinalIgnoreCase);

    private List<TrafficListItemViewModel> CollectCqTrafficRows(bool onlyDirect)
    {
        var rows = new List<TrafficListItemViewModel>();
        rows.AddRange(
            CqMessages()
                .Where(m => PassesDirectPacketFilter(onlyDirect, m.IsOutgoing, m.HeardDirect))
                .Select(TrafficListItemViewModel.FromMessage));
        rows.AddRange(
            CqBeacons()
                .Where(b => PassesDirectPacketFilter(onlyDirect, b.IsOutgoing, b.HeardDirect))
                .Select(TrafficListItemViewModel.FromBeacon));
        return rows;
    }

    /// <summary>
    /// Inbox conversation under peer <paramref name="other"/>: direct-to-me from that peer,
    /// plus our local replies (outgoing To=other). Digipeated echoes of our own TX are excluded.
    /// </summary>
    private static bool IsDirectConversationMessage(AprsMessage m, string myCall, string other)
    {
        if (string.IsNullOrEmpty(myCall) || string.IsNullOrEmpty(other) || IsCqMessage(m))
            return false;

        // Inbound: peer → me (never treat our own station as the peer).
        if (!m.IsOutgoing &&
            string.Equals(m.ToCallsign, myCall, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(m.FromCallsign, other, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(m.FromCallsign, myCall, StringComparison.OrdinalIgnoreCase))
            return true;

        // Our reply to that peer (local TX only).
        if (m.IsOutgoing &&
            string.Equals(m.ToCallsign, other, StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    /// <summary>True when a message is inbound Direct-to-me (creates/keeps an Inbox peer folder).</summary>
    private static bool IsDirectInboxMessage(AprsMessage m, string myCall) =>
        !string.IsNullOrEmpty(myCall) &&
        !m.IsOutgoing &&
        !IsCqMessage(m) &&
        !string.Equals(m.FromCallsign, myCall, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(m.ToCallsign, myCall, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when From or To is our configured callsign (Messages must not list these).</summary>
    public static bool InvolvesOwnCallsign(AprsMessage m, string myCall) =>
        !string.IsNullOrEmpty(myCall) &&
        (string.Equals(m.FromCallsign, myCall, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(m.ToCallsign, myCall, StringComparison.OrdinalIgnoreCase));

    private static string ThreadKeyFromStable(string stableKey) =>
        stableKey.StartsWith("thread|", StringComparison.Ordinal)
            ? stableKey["thread|".Length..]
            : stableKey;

    [RelayCommand]
    private void SortTrafficList(string? column)
    {
        if (string.IsNullOrWhiteSpace(column) || _trafficListSource.Count == 0)
            return;

        if (string.Equals(_trafficSortColumn, column, StringComparison.OrdinalIgnoreCase))
            _trafficSortAscending = !_trafficSortAscending;
        else
        {
            _trafficSortColumn = column;
            // Time defaults to newest-first; other columns start ascending.
            _trafficSortAscending = !string.Equals(column, "Time", StringComparison.OrdinalIgnoreCase);
        }

        ApplyTrafficSort(selectNewest: false);
    }

    private void ApplyTrafficSort(bool selectNewest)
    {
        IOrderedEnumerable<TrafficListItemViewModel> ordered = _trafficSortColumn switch
        {
            "From" => _trafficSortAscending
                ? _trafficListSource.OrderBy(r => r.From, StringComparer.OrdinalIgnoreCase)
                : _trafficListSource.OrderByDescending(r => r.From, StringComparer.OrdinalIgnoreCase),
            "To" => _trafficSortAscending
                ? _trafficListSource.OrderBy(r => r.To, StringComparer.OrdinalIgnoreCase)
                : _trafficListSource.OrderByDescending(r => r.To, StringComparer.OrdinalIgnoreCase),
            "Dir" => _trafficSortAscending
                ? _trafficListSource.OrderBy(r => r.Direction, StringComparer.OrdinalIgnoreCase)
                : _trafficListSource.OrderByDescending(r => r.Direction, StringComparer.OrdinalIgnoreCase),
            "Body" => _trafficSortAscending
                ? _trafficListSource.OrderBy(r => r.Body, StringComparer.OrdinalIgnoreCase)
                : _trafficListSource.OrderByDescending(r => r.Body, StringComparer.OrdinalIgnoreCase),
            "Direct" => _trafficSortAscending
                ? _trafficListSource.OrderBy(r => r.Direct, StringComparer.OrdinalIgnoreCase)
                : _trafficListSource.OrderByDescending(r => r.Direct, StringComparer.OrdinalIgnoreCase),
            "iGated" => _trafficSortAscending
                ? _trafficListSource.OrderBy(r => r.Igated, StringComparer.OrdinalIgnoreCase)
                : _trafficListSource.OrderByDescending(r => r.Igated, StringComparer.OrdinalIgnoreCase),
            _ => _trafficSortAscending
                ? _trafficListSource.OrderBy(r => r.TimestampUtc)
                : _trafficListSource.OrderByDescending(r => r.TimestampUtc)
        };

        var sorted = ordered.ThenByDescending(r => r.TimestampUtc).ToList();
        var previousPayload = SelectedTrafficItem?.Payload;
        _suppressTrafficSelection = true;
        try
        {
            TrafficListItems.Clear();
            foreach (var row in sorted)
                TrafficListItems.Add(row);
            OnPropertyChanged(nameof(HasTrafficList));
            OnPropertyChanged(nameof(HasNoTrafficList));

            TrafficListItemViewModel? select = null;
            if (selectNewest)
                select = sorted.FirstOrDefault();
            else if (previousPayload is not null)
                select = sorted.FirstOrDefault(r => ReferenceEquals(r.Payload, previousPayload))
                         ?? sorted.FirstOrDefault(r => PayloadsEqual(r.Payload, previousPayload));

            SelectedTrafficItem = select;
        }
        finally
        {
            _suppressTrafficSelection = false;
        }

        ShowTrafficItemDetails(SelectedTrafficItem);
    }

    private static bool PayloadsEqual(object a, object b) =>
        (a, b) switch
        {
            (AprsMessage ma, AprsMessage mb) =>
                ma.TimestampUtc == mb.TimestampUtc &&
                string.Equals(ma.FromCallsign, mb.FromCallsign, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(ma.ToCallsign, mb.ToCallsign, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(ma.Body, mb.Body, StringComparison.Ordinal) &&
                string.Equals(ma.MessageId, mb.MessageId, StringComparison.OrdinalIgnoreCase) &&
                ma.IsOutgoing == mb.IsOutgoing,
            (AprsBeacon ba, AprsBeacon bb) =>
                ba.TimestampUtc == bb.TimestampUtc &&
                string.Equals(ba.Callsign, bb.Callsign, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(ba.Comment, bb.Comment, StringComparison.Ordinal) &&
                ba.IsOutgoing == bb.IsOutgoing,
            _ => false
        };

    private void ShowTrafficItemDetails(TrafficListItemViewModel? item)
    {
        if (item?.Payload is AprsMessage msg)
        {
            DetailTitle = $"{msg.FromCallsign} → {msg.ToCallsign}  ({msg.TimestampDisplay})";
            SetStructuredDetail(
                AprsPacketDetail.BuildMessageFields(msg),
                AprsPacketDetail.BuildMessageRaw(msg));
            UpdateReplyTargetForMessage(msg);
            return;
        }

        if (item?.Payload is AprsBeacon beacon)
        {
            DetailTitle = $"{beacon.Callsign}  ({beacon.TimestampDisplay})";
            SetStructuredDetail(
                AprsPacketDetail.BuildBeaconFields(beacon),
                AprsPacketDetail.BuildBeaconRaw(beacon));
            SetDetailSymbol(beacon);
            CanReply = true;
            ReplyCallsign = beacon.Callsign;
            return;
        }

        ClearStructuredDetail();
        if (SelectedNode is { NodeKind: "direct" or "thread" or "outbox-call" or "beacon-call" })
        {
            DetailTitle = SelectedNode.Title;
            DetailBody = SelectedNode.Detail ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(SelectedNode.Callsign))
            {
                CanReply = true;
                ReplyCallsign = SelectedNode.NodeKind == "thread"
                    ? ThreadKeyFromStable(SelectedNode.StableKey)
                        .Split('&', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                        .FirstOrDefault() ?? SelectedNode.Callsign
                    : SelectedNode.Callsign;
            }
        }
    }

    /// <summary>
    /// Direct Inbox (and other inbound-to-me) → Reply prefills To with the sender.
    /// Outbox → prefills the original To. Overheard → prefills From of the selected row.
    /// </summary>
    private void UpdateReplyTargetForMessage(AprsMessage msg)
    {
        var myCall = _services.Settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant();
        var toMe = !string.IsNullOrEmpty(myCall) &&
                   string.Equals(msg.ToCallsign, myCall, StringComparison.OrdinalIgnoreCase);
        var onDirect = SelectedNode?.NodeKind == "direct";

        if (!msg.IsOutgoing && (toMe || onDirect))
        {
            CanReply = true;
            ReplyCallsign = msg.FromCallsign;
            return;
        }

        if (msg.IsOutgoing)
        {
            CanReply = true;
            ReplyCallsign = msg.ToCallsign;
            return;
        }

        CanReply = true;
        ReplyCallsign = msg.FromCallsign;
    }

    private void RefreshTrafficListIfSelected()
    {
        if (SelectedNode is { NodeKind: "direct" or "thread" or "outbox-call" or "beacon-call" } node)
            LoadTrafficListForNode(node);
    }

    /// <summary>
    /// Always allow the APRS-IS stoplight: connect path validates callsign/passcode and
    /// surfaces a clear Log + detail error when required fields are missing.
    /// </summary>
    public bool CanToggleAprsIs => true;

    [RelayCommand(CanExecute = nameof(CanToggleAprsIs))]
    private async Task ToggleAprsIsAsync()
    {
        if (_services.AprsIs.State is ConnectionState.Connected or ConnectionState.Connecting)
        {
            _services.AprsIs.SetEnabled(false);
            await _services.AprsIs.DisconnectAsync();
        }
        else
        {
            if (!_services.AprsIs.CanAttemptConnect(out var reason))
            {
                var message = reason ??
                    "APRS-IS: set a real callsign and passcode before connecting.";
                _services.Messages.AppendAprsIsHistory(message, HistoryLineKind.AprsIsError);
                ClearStructuredDetail();
                DetailTitle = "APRS-IS";
                DetailBody = message;
                RefreshConnectionStatus();
                return;
            }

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

    /// <summary>True when CQ (F2) can run: callsign + CQ message + valid gridsquare.</summary>
    public bool CanSendCq => _services.Settings.Current.Aprs.CanSendCq;

    /// <summary>Toolbar CQ tip: To=CQ as {message} @ {gridsquare}, with live example when set.</summary>
    public string CqButtonToolTip
    {
        get
        {
            var aprs = _services.Settings.Current.Aprs;
            return AprsSettings.BuildCqFormatToolTip(aprs.CqMessage, aprs.Gridsquare) + " (F2).";
        }
    }

    private void RefreshCanSendCq()
    {
        OnPropertyChanged(nameof(CanSendCq));
        OnPropertyChanged(nameof(CqButtonToolTip));
        SendCqCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanSendCq))]
    private async Task SendCqAsync()
    {
        try
        {
            await _services.Messages.SendCqAsync();
        }
        catch (Exception ex)
        {
            _services.Messages.AppendAprsIsHistory("CQ: " + ex.Message, HistoryLineKind.AprsIsError);
            ClearStructuredDetail();
            DetailTitle = "CQ failed";
            DetailBody = ex.Message;
        }
    }

    /// <summary>
    /// Delete the selected traffic-list row (single message/beacon) when the list has focus.
    /// Tree Delete / right-click use <see cref="DeleteStationNode"/> instead.
    /// </summary>
    [RelayCommand]
    private void DeleteSelectedTrafficItem()
    {
        if (SelectedTrafficItem?.Payload is AprsMessage listMsg)
        {
            _services.Messages.DeleteMessage(listMsg);
            return;
        }

        if (SelectedTrafficItem?.Payload is AprsBeacon listBeacon)
            _services.Messages.DeleteBeacon(listBeacon);
    }

    /// <summary>
    /// Delete key on the callsign tree: remove the whole selected station/thread folder,
    /// never a single list row.
    /// </summary>
    [RelayCommand]
    private void DeleteSelectedStation() => DeleteStationNode(SelectedNode);

    /// <summary>
    /// Remove every message/beacon under a callsign tree node (Direct / Messages / Outbox / Beacons).
    /// Root section headers are not deletable.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDeleteStationNode))]
    private void DeleteStationNode(TreeNodeViewModel? node)
    {
        if (!CanDeleteStationNode(node))
            return;

        var deleted = false;
        switch (node!.NodeKind)
        {
            case "direct" when !string.IsNullOrWhiteSpace(node.Callsign):
                deleted = _services.Messages.DeleteDirectConversation(node.Callsign!) > 0;
                break;
            case "thread":
                deleted = _services.Messages.DeleteThread(node.Callsign ?? ThreadKeyFromStable(node.StableKey)) > 0;
                break;
            case "outbox-call" when !string.IsNullOrWhiteSpace(node.Callsign):
                deleted = _services.Messages.DeleteOutboxForCallsign(node.Callsign!) > 0;
                break;
            case "cq":
                deleted = _services.Messages.DeleteCqMessages() > 0;
                break;
            case "beacon-call" when !string.IsNullOrWhiteSpace(node.Callsign):
                deleted = _services.Messages.DeleteBeaconsForCallsign(node.Callsign!) > 0;
                break;
        }

        if (!deleted)
            return;

        if (ReferenceEquals(SelectedNode, node) ||
            (SelectedNode is not null &&
             string.Equals(SelectedNode.StableKey, node.StableKey, StringComparison.Ordinal)))
        {
            SelectedNode = null;
            ClearTrafficList();
            DetailTitle = "Select a conversation, message, or beacon";
            DetailBody = string.Empty;
            ClearStructuredDetail();
            CanReply = false;
            ReplyCallsign = null;
        }

        // MessageService raises TrafficReset (async Post); rebuild now so the node disappears immediately.
        RebuildTree();
    }

    private static bool CanDeleteStationNode(TreeNodeViewModel? node) =>
        node is { NodeKind: "direct" or "thread" or "outbox-call" or "beacon-call" or "cq" };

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

    partial void OnCanReplyChanged(bool value) => ReplyCommand.NotifyCanExecuteChanged();

    [RelayCommand(CanExecute = nameof(CanReply))]
    private async Task ReplyAsync(Window? owner)
    {
        await ShowSendMessageAsync(owner, ReplyCallsign);
    }

    /// <summary>
    /// Callsign to prefill when double-clicking a traffic list row: message sender (From),
    /// or the counterpart To for own TX; beacon callsign for beacons.
    /// </summary>
    public static string? ResolveReplyToForTrafficRow(TrafficListItemViewModel? item) =>
        item?.Payload switch
        {
            AprsMessage { IsOutgoing: true } m => m.ToCallsign,
            AprsMessage m => m.FromCallsign,
            AprsBeacon b => b.Callsign,
            _ => null
        };

    /// <summary>Open Send Message with To=sender for the given traffic list row.</summary>
    public async Task ReplyToTrafficRowAsync(Window? owner, TrafficListItemViewModel? item)
    {
        var to = ResolveReplyToForTrafficRow(item);
        if (string.IsNullOrWhiteSpace(to))
            return;
        await ShowSendMessageAsync(owner, to);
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

        // Callsign may have become usable (or placeholder) — refresh connect affordance.
        OnPropertyChanged(nameof(CanToggleAprsIs));
        ToggleAprsIsCommand.NotifyCanExecuteChanged();
        RefreshCanSendCq();

        if (!Models.Settings.AprsSettings.IsUsableStationCallsign(_services.Settings.Current.Aprs.Callsign) &&
            _services.AprsIs.State is ConnectionState.Connected or ConnectionState.Connecting)
        {
            _services.AprsIs.SetEnabled(false);
            _ = _services.AprsIs.DisconnectAsync();
        }

        RebuildTree();
        RefreshConnectionStatus();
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

        if (!accepted)
            return;

        // Allow-list digipeater changes affect tree callsign colors even when connect settings are unchanged.
        RebuildTree();

        if (!vm.ConnectionSettingsChanged)
            return;

        if (_services.Settings.Current.AprsIs.ConnectAutomatically && _services.AprsIs.IsEnabled)
            _ = _services.AprsIs.ConnectAsync();
        else
            _ = _services.AprsIs.DisconnectAsync();
    }

    [RelayCommand]
    private async Task OpenAboutAsync(Window? owner)
    {
        var win = new AboutWindow();
        if (owner is not null)
            await win.ShowDialog(owner);
        else
            win.Show();
    }

    private async Task ShowSendMessageAsync(Window? owner, string? prefillTo, string? prefillBody = null)
    {
        var vm = new SendMessageViewModel(_services.Settings, _services.Messages, prefillTo, prefillBody);
        var win = new SendMessageWindow { DataContext = vm };
        if (owner is not null)
            await win.ShowDialog(owner);
        else
            win.Show();
    }

    /// <summary>
    /// Outbox Re-send: open Send Message with the same To + body (new msg id on send).
    /// No one-click TX retry path exists yet — prefer the compose form.
    /// </summary>
    public bool CanResendOutboxMessage(TrafficListItemViewModel? item) =>
        item?.Payload is AprsMessage { IsOutgoing: true };

    public async Task ResendOutboxMessageAsync(Window? owner, TrafficListItemViewModel? item)
    {
        if (item?.Payload is not AprsMessage { IsOutgoing: true } msg)
            return;

        SelectedTrafficItem = item;
        await ShowSendMessageAsync(owner, msg.ToCallsign, msg.Body);
    }

    /// <summary>Tree Outbox callsign → Re-send latest outgoing message to that callsign.</summary>
    public async Task ResendLatestOutboxForCallsignAsync(Window? owner, string? toCallsign)
    {
        if (string.IsNullOrWhiteSpace(toCallsign))
            return;

        var latest = OutboxMessages(toCallsign)
            .OrderByDescending(m => m.TimestampUtc)
            .FirstOrDefault();
        if (latest is null)
            return;

        await ShowSendMessageAsync(owner, latest.ToCallsign, latest.Body);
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
        OnPropertyChanged(nameof(CanToggleAprsIs));
        ToggleAprsIsCommand.NotifyCanExecuteChanged();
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

        if (IsCqMessage(message))
        {
            // All To=CQ traffic → dedicated CQ root (not Outbox/Messages callsign "CQ").
            RefreshCqRoot();
            if (!message.IsOutgoing &&
                !string.Equals(message.FromCallsign, myCall, StringComparison.OrdinalIgnoreCase))
            {
                MarkUnread(_cqRoot.StableKey);
                // Same Assets/beep.wav as Inbox for live inbound To=CQ.
                if (_inboundBeepEnabled)
                    DirectInboxBeep.Play();
            }
        }
        else if (message.IsOutgoing)
        {
            // Own Sent → Outbox. Replies to an Inbox peer also refresh that peer folder.
            var to = message.ToCallsign.ToUpperInvariant();
            UpsertMessageFolderNode(
                _outboxRoot,
                nodeKind: "outbox-call",
                displayKey: to,
                stableKey: $"outbox-call|{to}",
                callsign: to,
                messages: OutboxMessages(to),
                symbolCallsign: to);

            if (HasInboxPeer(myCall, to))
            {
                UpsertMessageFolderNode(
                    _directInbox,
                    nodeKind: "direct",
                    displayKey: to,
                    stableKey: $"direct|{to}",
                    callsign: to,
                    messages: DirectConversationMessages(myCall, to),
                    symbolCallsign: to);
            }
        }
        else if (IsDirectInboxMessage(message, myCall))
        {
            var other = message.FromCallsign.ToUpperInvariant();
            var stableKey = $"direct|{other}";
            UpsertMessageFolderNode(
                _directInbox,
                nodeKind: "direct",
                displayKey: other,
                stableKey: stableKey,
                callsign: other,
                messages: DirectConversationMessages(myCall, other),
                symbolCallsign: other);
            // Hidden ACK rows still update Sent ✓ via MessageService; no unread/beep noise.
            if (PassesAckVisibilityFilter(
                    _services.Settings.Current.Aprs.ShowAckMessagesInTraffic, message))
            {
                MarkUnread(stableKey);
                if (_inboundBeepEnabled)
                    DirectInboxBeep.Play();
            }
        }
        else if (!InvolvesOwnCallsign(message, myCall))
        {
            // Overheard third-party traffic only — never our own callsign under Messages.
            var threadKey = AprsMessage.ThreadKey(message.FromCallsign, message.ToCallsign);
            var threadMessages = ThreadMessages(threadKey).ToList();
            var symbolCall = threadMessages
                .OrderByDescending(m => m.TimestampUtc)
                .Select(m => m.FromCallsign)
                .FirstOrDefault();
            var stableKey = $"thread|{threadKey}";
            UpsertMessageFolderNode(
                _messagesRoot,
                nodeKind: "thread",
                displayKey: threadKey,
                stableKey: stableKey,
                callsign: threadKey,
                messages: threadMessages,
                symbolCallsign: symbolCall);
            MarkUnread(stableKey);
        }

        // Inbox/Outbox grids honor ShowAckMessagesInTraffic; store still holds the row.
        if (ShouldShowMessageInOpenTrafficList(message))
            UpsertTrafficListRow(TrafficListItemViewModel.FromMessage(message));
    }

    /// <summary>
    /// Hidden ACK rows must not appear in an open Inbox/Outbox list; other tree nodes unchanged.
    /// </summary>
    private bool ShouldShowMessageInOpenTrafficList(AprsMessage message)
    {
        if (PassesAckVisibilityFilter(
                _services.Settings.Current.Aprs.ShowAckMessagesInTraffic, message))
            return true;
        return SelectedNode is not { NodeKind: "direct" or "outbox-call" };
    }

    private void UpsertBeacon(AprsBeacon beacon)
    {
        var onlyDirect = OnlyShowDirectPackets;
        if (!PassesDirectPacketFilter(onlyDirect, beacon.IsOutgoing, beacon.HeardDirect))
            return;

        var call = beacon.Callsign.ToUpperInvariant();
        var beacons = BeaconMessages(call).ToList();
        var stableKey = $"beacon-call|{call}";
        UpsertBeaconFolderNode(call, beacons);
        MarkUnread(stableKey);
        RefreshSymbolsForCallsign(call);

        // Beacons with CQ in the comment also live under the CQ root (same as To=CQ messages).
        if (IsCqBeacon(beacon))
        {
            RefreshCqRoot();
            if (!beacon.IsOutgoing)
            {
                MarkUnread(_cqRoot.StableKey);
                if (_inboundBeepEnabled)
                    DirectInboxBeep.Play();
            }
        }

        UpsertTrafficListRow(TrafficListItemViewModel.FromBeacon(beacon));
    }

    private void RemoveMessageNode(AprsMessage message)
    {
        var myCall = _services.Settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant() ?? string.Empty;

        if (IsCqMessage(message))
        {
            RefreshCqRoot();
        }
        else if (message.IsOutgoing)
        {
            var to = message.ToCallsign.ToUpperInvariant();
            UpsertMessageFolderNode(
                _outboxRoot,
                nodeKind: "outbox-call",
                displayKey: to,
                stableKey: $"outbox-call|{to}",
                callsign: to,
                messages: OutboxMessages(to),
                symbolCallsign: to);

            if (HasInboxPeer(myCall, to) ||
                _directInbox.Children.Any(c =>
                    string.Equals(c.Callsign, to, StringComparison.OrdinalIgnoreCase)))
            {
                UpsertMessageFolderNode(
                    _directInbox,
                    nodeKind: "direct",
                    displayKey: to,
                    stableKey: $"direct|{to}",
                    callsign: to,
                    messages: DirectConversationMessages(myCall, to),
                    symbolCallsign: to);
            }
        }
        else if (IsDirectInboxMessage(message, myCall))
        {
            var other = message.FromCallsign.ToUpperInvariant();
            UpsertMessageFolderNode(
                _directInbox,
                nodeKind: "direct",
                displayKey: other,
                stableKey: $"direct|{other}",
                callsign: other,
                messages: DirectConversationMessages(myCall, other),
                symbolCallsign: other);
        }
        else if (!InvolvesOwnCallsign(message, myCall))
        {
            var threadKey = AprsMessage.ThreadKey(message.FromCallsign, message.ToCallsign);
            var threadMessages = ThreadMessages(threadKey).ToList();
            var symbolCall = threadMessages
                .OrderByDescending(m => m.TimestampUtc)
                .Select(m => m.FromCallsign)
                .FirstOrDefault();
            UpsertMessageFolderNode(
                _messagesRoot,
                nodeKind: "thread",
                displayKey: threadKey,
                stableKey: $"thread|{threadKey}",
                callsign: threadKey,
                messages: threadMessages,
                symbolCallsign: symbolCall);
        }

        RemoveTrafficListPayload(message);
    }

    private void RemoveBeaconNode(AprsBeacon beacon)
    {
        var call = beacon.Callsign.ToUpperInvariant();
        UpsertBeaconFolderNode(call, BeaconMessages(call).ToList());
        RefreshSymbolsForCallsign(call);
        if (IsCqBeacon(beacon))
            RefreshCqRoot();
        RemoveTrafficListPayload(beacon);
    }

    private IEnumerable<AprsMessage> DirectConversationMessages(string myCall, string other) =>
        _services.Messages.Messages
            .Where(m => IsDirectConversationMessage(m, myCall, other))
            .Where(m => PassesInboxConversationFilter(OnlyShowDirectPackets, m))
            .Where(m => PassesAckVisibilityFilter(
                _services.Settings.Current.Aprs.ShowAckMessagesInTraffic, m));

    /// <summary>True when Inbox already has (or should have) a peer folder from inbound Direct-to-me.</summary>
    private bool HasInboxPeer(string myCall, string peerCallsign) =>
        _services.Messages.Messages.Any(m =>
            IsDirectInboxMessage(m, myCall) &&
            string.Equals(m.FromCallsign, peerCallsign, StringComparison.OrdinalIgnoreCase));

    private IEnumerable<AprsMessage> ThreadMessages(string threadKey) =>
        _services.Messages.Messages
            .Where(m => !m.IsOutgoing &&
                        !IsCqMessage(m) &&
                        !InvolvesOwnCallsign(
                            m,
                            _services.Settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant() ?? string.Empty) &&
                        string.Equals(
                            AprsMessage.ThreadKey(m.FromCallsign, m.ToCallsign),
                            threadKey,
                            StringComparison.OrdinalIgnoreCase))
            .Where(m => PassesDirectPacketFilter(OnlyShowDirectPackets, m.IsOutgoing, m.HeardDirect));

    private IEnumerable<AprsMessage> OutboxMessages(string toCallsign) =>
        _services.Messages.Messages
            .Where(m => m.IsOutgoing &&
                        !IsCqMessage(m) &&
                        string.Equals(m.ToCallsign, toCallsign, StringComparison.OrdinalIgnoreCase))
            .Where(m => PassesAckVisibilityFilter(
                _services.Settings.Current.Aprs.ShowAckMessagesInTraffic, m));

    private IEnumerable<AprsMessage> CqMessages() =>
        _services.Messages.Messages.Where(IsCqMessage);

    private IEnumerable<AprsBeacon> CqBeacons() =>
        _services.Messages.Beacons.Where(IsCqBeacon);

    private IEnumerable<AprsBeacon> BeaconMessages(string callsign) =>
        _services.Messages.Beacons
            .Where(b => string.Equals(b.Callsign, callsign, StringComparison.OrdinalIgnoreCase))
            .Where(b => PassesDirectPacketFilter(OnlyShowDirectPackets, b.IsOutgoing, b.HeardDirect));

    private void RefreshCqRoot()
    {
        var onlyDirect = OnlyShowDirectPackets;
        var cqMessages = CqMessages()
            .Where(m => PassesDirectPacketFilter(onlyDirect, m.IsOutgoing, m.HeardDirect))
            .OrderBy(m => m.TimestampUtc)
            .ToList();
        var cqBeacons = CqBeacons()
            .Where(b => PassesDirectPacketFilter(onlyDirect, b.IsOutgoing, b.HeardDirect))
            .OrderBy(b => b.TimestampUtc)
            .ToList();
        var count = cqMessages.Count + cqBeacons.Count;

        if (count == 0)
        {
            _unreadKeys.Remove(_cqRoot.StableKey);
            _cqRoot.Title = "CQ";
            _cqRoot.Detail = null;
            _cqRoot.Highlight = TreeCallsignHighlight.None;
            _cqRoot.HasUnread = false;
            if (SelectedNode is { NodeKind: "cq" })
            {
                // Keep selection; list just goes empty.
                ClearStructuredDetail();
            }

            return;
        }

        _cqRoot.Title = $"CQ  ({count})";
        _cqRoot.Detail = BuildCqSectionDetail(cqMessages, cqBeacons);
        _cqRoot.Highlight = cqMessages.Count > 0
            ? ResolveMessageHighlight(cqMessages)
            : ResolveBeaconHighlight(cqBeacons);
        _cqRoot.HasUnread = _unreadKeys.Contains(_cqRoot.StableKey);
    }

    private void UpsertMessageFolderNode(
        TreeNodeViewModel parent,
        string nodeKind,
        string displayKey,
        string stableKey,
        string callsign,
        IEnumerable<AprsMessage> messages,
        string? symbolCallsign)
    {
        var ordered = messages.OrderBy(m => m.TimestampUtc).ToList();
        var existing = parent.Children.FirstOrDefault(c =>
            string.Equals(c.StableKey, stableKey, StringComparison.Ordinal));

        if (ordered.Count == 0)
        {
            _unreadKeys.Remove(stableKey);
            if (existing is not null)
            {
                if (ReferenceEquals(SelectedNode, existing))
                {
                    SelectedNode = null;
                    ClearTrafficList();
                }

                parent.Children.Remove(existing);
            }

            return;
        }

        var title = $"{displayKey}  ({ordered.Count})";
        var highlight = ResolveMessageHighlight(ordered);
        var detail = BuildThreadDetail(ordered);
        var symbol = ResolveSymbolImage(symbolCallsign);

        if (existing is not null)
        {
            existing.Title = title;
            existing.Highlight = highlight;
            existing.Detail = detail;
            existing.SymbolImage = symbol;
            existing.HasUnread = _unreadKeys.Contains(stableKey);
            return;
        }

        InsertSortedByCallsign(parent.Children, new TreeNodeViewModel
        {
            Title = title,
            NodeKind = nodeKind,
            Callsign = callsign,
            StableKey = stableKey,
            IsExpanded = false,
            Detail = detail,
            Highlight = highlight,
            SymbolImage = symbol,
            HasUnread = _unreadKeys.Contains(stableKey)
        });
    }

    private void MarkUnread(string stableKey)
    {
        if (string.IsNullOrEmpty(stableKey))
            return;

        _unreadKeys.Add(stableKey);
        var node = FindNodeByKey(RootNodes, stableKey);
        if (node is not null)
            node.HasUnread = true;
    }

    private void ClearUnread(string stableKey)
    {
        if (string.IsNullOrEmpty(stableKey))
            return;

        if (!_unreadKeys.Remove(stableKey))
            return;

        var node = FindNodeByKey(RootNodes, stableKey);
        if (node is not null)
            node.HasUnread = false;
    }

    private void UpsertBeaconFolderNode(string callsign, List<AprsBeacon> beacons)
    {
        var ordered = beacons.OrderBy(b => b.TimestampUtc).ToList();
        var stableKey = $"beacon-call|{callsign}";
        var existing = _beaconsRoot.Children.FirstOrDefault(c =>
            string.Equals(c.StableKey, stableKey, StringComparison.Ordinal));

        if (ordered.Count == 0)
        {
            _unreadKeys.Remove(stableKey);
            if (existing is not null)
            {
                if (ReferenceEquals(SelectedNode, existing))
                {
                    SelectedNode = null;
                    ClearTrafficList();
                }

                _beaconsRoot.Children.Remove(existing);
            }

            return;
        }

        var title = $"{callsign}  ({ordered.Count})";
        var highlight = ResolveBeaconHighlight(ordered);
        var symbol = ResolveSymbolImage(callsign);

        if (existing is not null)
        {
            existing.Title = title;
            existing.Highlight = highlight;
            existing.SymbolImage = symbol;
            existing.HasUnread = _unreadKeys.Contains(stableKey);
            return;
        }

        InsertSortedByCallsign(_beaconsRoot.Children, new TreeNodeViewModel
        {
            Title = title,
            NodeKind = "beacon-call",
            Callsign = callsign,
            StableKey = stableKey,
            IsExpanded = false,
            Highlight = highlight,
            SymbolImage = symbol,
            HasUnread = _unreadKeys.Contains(stableKey)
        });
    }

    /// <summary>
    /// Direct/green: empty path or unused vias only (no '*'). Yellow: allow-list digi used ('*').
    /// Source on the allow list alone is not yellow. Direct wins over yellow. Own TX ignored.
    /// </summary>
    private TreeCallsignHighlight ResolveMessageHighlight(IEnumerable<AprsMessage> messages)
    {
        var allowed = _services.Settings.Current.AprsIs.AllowedIgateDigipeaters;
        var anyDirect = false;
        var viaAllow = false;
        foreach (var m in messages)
        {
            if (m.IsOutgoing)
                continue;
            if (m.HeardDirect || !IgateSubmitPolicy.PathHasUsedDigi(m.DigipeaterPath))
                anyDirect = true;
            else if (IgateSubmitPolicy.PathContainsUsedAllowedDigi(m.DigipeaterPath, allowed))
                viaAllow = true;
        }

        if (anyDirect)
            return TreeCallsignHighlight.Direct;
        return viaAllow ? TreeCallsignHighlight.ViaAllowList : TreeCallsignHighlight.None;
    }

    private TreeCallsignHighlight ResolveBeaconHighlight(IEnumerable<AprsBeacon> beacons)
    {
        var allowed = _services.Settings.Current.AprsIs.AllowedIgateDigipeaters;
        var anyDirect = false;
        var viaAllow = false;
        foreach (var b in beacons)
        {
            if (b.IsOutgoing)
                continue;
            if (b.HeardDirect || !IgateSubmitPolicy.PathHasUsedDigi(b.Path))
                anyDirect = true;
            else if (IgateSubmitPolicy.PathContainsUsedAllowedDigi(b.Path, allowed))
                viaAllow = true;
        }

        if (anyDirect)
            return TreeCallsignHighlight.Direct;
        return viaAllow ? TreeCallsignHighlight.ViaAllowList : TreeCallsignHighlight.None;
    }

    private static void InsertSortedByCallsign(ObservableCollection<TreeNodeViewModel> children, TreeNodeViewModel node)
    {
        var key = node.Callsign ?? node.Title;
        var index = 0;
        for (; index < children.Count; index++)
        {
            var other = children[index].Callsign ?? children[index].Title;
            if (string.Compare(key, other, StringComparison.OrdinalIgnoreCase) < 0)
                break;
        }

        children.Insert(index, node);
    }

    private Bitmap? ResolveSymbolImage(string? callsign)
    {
        if (string.IsNullOrWhiteSpace(callsign))
            return null;

        // Thread keys are "CALLA & CALLB" — use the left callsign for a best-effort icon.
        var lookup = callsign.Contains('&', StringComparison.Ordinal)
            ? callsign.Split('&', 2, StringSplitOptions.TrimEntries)[0]
            : callsign.Trim();

        foreach (var beacon in _services.Messages.Beacons
                     .Where(b => string.Equals(b.Callsign, lookup, StringComparison.OrdinalIgnoreCase))
                     .OrderByDescending(b => b.TimestampUtc))
        {
            if (!AprsPacketDetail.TryGetBeaconSymbol(beacon, out var table, out var code, out _))
                continue;

            try
            {
                // Icon rendering needs a live Avalonia platform; unit tests skip the bitmap.
                return AprsSymbolCatalog.GetIcon(table, code, size: 16);
            }
            catch
            {
                return null;
            }
        }

        return null;
    }

    private void RefreshSymbolsForCallsign(string callsign)
    {
        var image = ResolveSymbolImage(callsign);
        foreach (var parent in new[] { _directInbox, _outboxRoot, _beaconsRoot })
        {
            foreach (var child in parent.Children)
            {
                if (string.Equals(child.Callsign, callsign, StringComparison.OrdinalIgnoreCase))
                    child.SymbolImage = image;
            }
        }

        foreach (var child in _messagesRoot.Children)
        {
            if (child.Callsign is null)
                continue;
            if (child.Callsign.Contains(callsign, StringComparison.OrdinalIgnoreCase))
                child.SymbolImage = ResolveSymbolImage(child.Callsign);
        }
    }

    private bool SelectedNodeOwnsPayload(object payload) =>
        SelectedNode is { NodeKind: "direct" or "thread" or "outbox-call" or "beacon-call" or "cq" } node &&
        NodeOwnsPayload(node, payload);

    private bool NodeOwnsPayload(TreeNodeViewModel node, object payload)
    {
        var myCall = _services.Settings.Current.Aprs.Callsign?.Trim().ToUpperInvariant() ?? string.Empty;
        return (node.NodeKind, payload) switch
        {
            ("direct", AprsMessage m) when !string.IsNullOrWhiteSpace(node.Callsign) =>
                IsDirectConversationMessage(m, myCall, node.Callsign!),
            ("thread", AprsMessage m) =>
                !m.IsOutgoing &&
                !IsCqMessage(m) &&
                !InvolvesOwnCallsign(m, myCall) &&
                string.Equals(
                    AprsMessage.ThreadKey(m.FromCallsign, m.ToCallsign),
                    node.Callsign ?? ThreadKeyFromStable(node.StableKey),
                    StringComparison.OrdinalIgnoreCase),
            ("outbox-call", AprsMessage m) when !string.IsNullOrWhiteSpace(node.Callsign) =>
                m.IsOutgoing &&
                !IsCqMessage(m) &&
                string.Equals(m.ToCallsign, node.Callsign, StringComparison.OrdinalIgnoreCase),
            ("cq", AprsMessage m) =>
                IsCqMessage(m),
            ("cq", AprsBeacon b) =>
                IsCqBeacon(b),
            ("beacon-call", AprsBeacon b) when !string.IsNullOrWhiteSpace(node.Callsign) =>
                string.Equals(b.Callsign, node.Callsign, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private void UpsertTrafficListRow(TrafficListItemViewModel row)
    {
        if (!SelectedNodeOwnsPayload(row.Payload))
            return;

        var srcIdx = _trafficListSource.FindIndex(r => PayloadsEqual(r.Payload, row.Payload));
        if (srcIdx >= 0)
            _trafficListSource[srcIdx] = row;
        else
            _trafficListSource.Add(row);

        // Only reshuffle the open conversation's rows — never touch the tree.
        ApplyTrafficSort(selectNewest: false);
    }

    private void RemoveTrafficListPayload(object payload)
    {
        _trafficListSource.RemoveAll(r => PayloadsEqual(r.Payload, payload));

        var removedSelected = SelectedTrafficItem is not null &&
                              PayloadsEqual(SelectedTrafficItem.Payload, payload);
        for (var i = TrafficListItems.Count - 1; i >= 0; i--)
        {
            if (PayloadsEqual(TrafficListItems[i].Payload, payload))
                TrafficListItems.RemoveAt(i);
        }

        OnPropertyChanged(nameof(HasTrafficList));
        OnPropertyChanged(nameof(HasNoTrafficList));

        if (removedSelected)
        {
            SelectedTrafficItem = TrafficListItems.FirstOrDefault();
            ShowTrafficItemDetails(SelectedTrafficItem);
        }

        if (SelectedNode is { NodeKind: "direct" or "thread" or "outbox-call" or "beacon-call" or "cq" } &&
            TrafficListItems.Count == 0)
        {
            // Folder may still exist with filtered-out rows; keep node, clear details.
            ClearStructuredDetail();
        }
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

        _directInbox.IsExpanded = expansion.GetValueOrDefault(_directInbox.StableKey, true);
        _messagesRoot.IsExpanded = expansion.GetValueOrDefault(_messagesRoot.StableKey, true);
        _beaconsRoot.IsExpanded = expansion.GetValueOrDefault(_beaconsRoot.StableKey, true);
        _outboxRoot.IsExpanded = expansion.GetValueOrDefault(_outboxRoot.StableKey, true);

        var onlyDirect = OnlyShowDirectPackets;

        // Inbox peers come from inbound Direct-to-me; folder lists inbound + our replies.
        var inboxPeers = _services.Messages.Messages
            .Where(m => IsDirectInboxMessage(m, myCall))
            .Where(m => PassesDirectPacketFilter(onlyDirect, m.IsOutgoing, m.HeardDirect))
            .Select(m => m.FromCallsign.ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase);

        foreach (var peer in inboxPeers)
        {
            var ordered = DirectConversationMessages(myCall, peer)
                .OrderBy(m => m.TimestampUtc)
                .ToList();
            if (ordered.Count == 0)
                continue;
            var key = $"direct|{peer}";
            _directInbox.Children.Add(new TreeNodeViewModel
            {
                Title = $"{peer}  ({ordered.Count})",
                NodeKind = "direct",
                Callsign = peer,
                StableKey = key,
                IsExpanded = false,
                Detail = BuildThreadDetail(ordered),
                Highlight = ResolveMessageHighlight(ordered),
                SymbolImage = ResolveSymbolImage(peer),
                HasUnread = _unreadKeys.Contains(key)
            });
        }

        // Overheard Messages: third-party only — never our own callsign, CQ, or Outbox/Sent.
        var overheard = _services.Messages.Messages
            .Where(m => !m.IsOutgoing && !IsCqMessage(m) && !InvolvesOwnCallsign(m, myCall))
            .Where(m => PassesDirectPacketFilter(onlyDirect, m.IsOutgoing, m.HeardDirect))
            .GroupBy(m => AprsMessage.ThreadKey(m.FromCallsign, m.ToCallsign))
            .OrderBy(g => g.Key);

        foreach (var group in overheard)
        {
            var ordered = group.OrderBy(m => m.TimestampUtc).ToList();
            if (ordered.Count == 0)
                continue;
            var key = $"thread|{group.Key}";
            var symbolCall = ordered
                .OrderByDescending(m => m.TimestampUtc)
                .Select(m => m.FromCallsign)
                .FirstOrDefault();
            _messagesRoot.Children.Add(new TreeNodeViewModel
            {
                Title = $"{group.Key}  ({ordered.Count})",
                NodeKind = "thread",
                Callsign = group.Key, // thread key "CALLA & CALLB" for list lookup
                StableKey = key,
                IsExpanded = false,
                Detail = BuildThreadDetail(ordered),
                Highlight = ResolveMessageHighlight(ordered),
                SymbolImage = ResolveSymbolImage(symbolCall),
                HasUnread = _unreadKeys.Contains(key)
            });
        }

        RefreshCqRoot();

        foreach (var beaconGroup in _services.Messages.Beacons
                     .Where(b => PassesDirectPacketFilter(onlyDirect, b.IsOutgoing, b.HeardDirect))
                     .GroupBy(b => b.Callsign.ToUpperInvariant())
                     .OrderBy(g => g.Key))
        {
            var ordered = beaconGroup.OrderBy(b => b.TimestampUtc).ToList();
            if (ordered.Count == 0)
                continue;
            var key = $"beacon-call|{beaconGroup.Key}";
            _beaconsRoot.Children.Add(new TreeNodeViewModel
            {
                Title = $"{beaconGroup.Key}  ({ordered.Count})",
                NodeKind = "beacon-call",
                Callsign = beaconGroup.Key,
                StableKey = key,
                IsExpanded = false,
                Highlight = ResolveBeaconHighlight(ordered),
                SymbolImage = ResolveSymbolImage(beaconGroup.Key),
                HasUnread = _unreadKeys.Contains(key)
            });
        }

        var outboxPeers = _services.Messages.Messages
            .Where(m => m.IsOutgoing && !IsCqMessage(m))
            .Select(m => m.ToCallsign.ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase);

        foreach (var peer in outboxPeers)
        {
            var ordered = OutboxMessages(peer).OrderBy(m => m.TimestampUtc).ToList();
            if (ordered.Count == 0)
                continue;
            var key = $"outbox-call|{peer}";
            _outboxRoot.Children.Add(new TreeNodeViewModel
            {
                Title = $"{peer}  ({ordered.Count})",
                NodeKind = "outbox-call",
                Callsign = peer,
                StableKey = key,
                IsExpanded = false,
                Detail = BuildThreadDetail(ordered),
                SymbolImage = ResolveSymbolImage(peer)
            });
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

    private static string BuildCqSectionDetail(
        IReadOnlyList<AprsMessage> messages,
        IReadOnlyList<AprsBeacon> beacons)
    {
        var sb = new StringBuilder();
        foreach (var item in messages.Cast<object>().Concat(beacons)
                     .OrderBy(o => o switch
                     {
                         AprsMessage m => m.TimestampUtc,
                         AprsBeacon b => b.TimestampUtc,
                         _ => DateTimeOffset.MinValue
                     }))
        {
            switch (item)
            {
                case AprsMessage msg:
                    sb.AppendLine($"[{msg.TimestampDisplay}] {msg.FromCallsign} → {msg.ToCallsign}");
                    sb.AppendLine(msg.Body);
                    sb.AppendLine();
                    break;
                case AprsBeacon beacon:
                    sb.AppendLine($"[{beacon.TimestampDisplay}] {beacon.Callsign} (beacon)");
                    sb.AppendLine(beacon.Summary);
                    sb.AppendLine();
                    break;
            }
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
