using System.Diagnostics.CodeAnalysis;
using Laveyana.Maui.UI.Core;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Layouts;
using Microsoft.Maui.Graphics;
using System.Diagnostics;

namespace Laveyana.Maui.UI.Notifications;

/// <summary>A reusable overlay for progress, actions, and dismissible messages.</summary>
public sealed partial class UiNotificationHost : IDisposable
{
    private readonly Grid _host;
    private readonly Func<double> _topInset;
    private bool _disposed, _suspended;
    private bool _workspaceOwned;
    internal Grid Surface => _host;

    internal void TransferToWorkspace()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_workspaceOwned) throw new InvalidOperationException("The notification host already belongs to a workspace.");
        _workspaceOwned = true;
    }
    private double _effectiveTopInset;
    private UiJobNotificationAdapter? _jobs;
    private long _rejected, _evicted, _progressFrames;
    private UiNotification? _revealPending;
    private bool _revealScheduled;
    internal bool PresentationPaused => _suspended || _displayFramesPaused;

    /// <summary>Gets the most recent presentation diagnostic, if any.</summary>
    public UiError? LastError { get; private set; }

    internal void ReportError(string code, Exception failure) => LastError = new(code,
        string.IsNullOrWhiteSpace(failure.Message) ? "Notification presentation failed." : failure.Message);

    /// <summary>Samples live cards and cumulative pressure counters on the owning dispatcher.</summary>
    public UiNotificationUsage GetUsage()
    {
        int running = 0, transient = 0, retained = 0;
        foreach (var item in _notifications)
        {
            if (item.IsRunning) running++;
            else if (item.Retained) retained++;
            else transient++;
        }
        return new(running, transient, retained, _rejected, _evicted, _progressFrames);
    }
    internal UiNotificationStyle Style { get; }
    internal IDispatcher Dispatcher => _host.Dispatcher;

    /// <summary>Attaches a notification overlay to the provided grid. Use the same UI thread for all operations.</summary>
    public UiNotificationHost(Grid host, UiNotificationStyle? style = null, Func<double>? topInset = null)
        : this(null, host, style, topInset)
    {
    }

    private UiNotificationHost(Action? onFrameDemandChanged, Grid host, UiNotificationStyle? style, Func<double>? topInset)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        Style = style ?? new();
        ArgumentNullException.ThrowIfNull(Style.Policy);
        Style.Policy.Validate();
        _topInset = topInset ?? (() => 0);
        _onFrameDemandChanged = onFrameDemandChanged;
        try
        {
            InitializeNotifications();
            _host.Loaded += OnLoaded;
            _host.Unloaded += OnUnloaded;
        }
        catch (Exception failure)
        {
            try { Dispose(); }
            catch (Exception cleanup) { throw new AggregateException("Notification attachment and cleanup failed.", failure, cleanup).Flatten(); }
            throw;
        }
    }

    private void OnSizeChanged(object? sender, EventArgs args) => RefreshInsets();

    private void OnLoaded(object? sender, EventArgs args)
    {
        _suspended = false;
        RefreshPresentationAvailability();
    }

    private void OnUnloaded(object? sender, EventArgs args)
    {
        _suspended = true;
        RefreshPresentationAvailability();
    }

    private void RefreshPresentationAvailability()
    {
        bool paused = PresentationPaused;
        _lastProgressFrame = null;
        _jobs?.Suspend(paused);
        if (paused)
        {
            _revealPending = null;
            _notificationProgressTimer?.Stop();
            foreach (var item in _notifications) item.SuspendExpiry();
            FinishDisplayMotion();
        }
        else
        {
            foreach (var item in _notifications) item.ScheduleExpiry();
            if (_notifications.Any(item => item.NeedsProgressAnimation)) EnsureNotificationProgressTimer();
        }
        SyncFrameDemand();
    }

    private readonly VerticalStackLayout _notificationCards = new() { Spacing = 8 };
    private readonly List<UiNotification> _notifications = [];
    private ScrollView? _notificationOverlay;
    private readonly VerticalStackLayout _compactCards = new() { Spacing = 8 };
    private ScrollView? _compactOverlay;
    private AbsoluteLayout? _flightLayer;
    private Button? _clearCompleted;
    private double _compactRightInset = 12;
    internal bool SplitFlow => Style.SplitNotificationFlow;
    private IDispatcherTimer? _notificationProgressTimer;
    internal int PinnedNotificationSeconds { get; private set; } = 5;
    internal int TransientNotificationSeconds { get; private set; } = 8;

    /// <summary>Sets deadlines in seconds for compacting or dismissing notifications.</summary>
    public void SetNotificationTimeouts(int pinned, int transient)
    {
        pinned = Math.Clamp(pinned, 3, 60);
        transient = Math.Clamp(transient, 3, 60);
        if (PinnedNotificationSeconds == pinned && TransientNotificationSeconds == transient) return;
        PinnedNotificationSeconds = pinned;
        TransientNotificationSeconds = transient;
        foreach (var item in _notifications) item.ScheduleExpiry();
    }

    internal void EnsureNotificationProgressTimer()
    {
        if (_disposed || PresentationPaused || ReducesMotion) return;
        if (_onFrameDemandChanged is not null)
        {
            SyncFrameDemand();
            return;
        }
        if (_notificationProgressTimer is null)
        {
            _notificationProgressTimer = Dispatcher.CreateTimer();
            _notificationProgressTimer.Interval = TimeSpan.FromSeconds(1d / Style.Policy.ProgressFramesPerSecond);
            _notificationProgressTimer.Tick += OnProgressTick;
        }
        if (!_notificationProgressTimer.IsRunning) _notificationProgressTimer.Start();
    }

    internal void RefreshProgressDemand()
    {
        if (!_notifications.Any(item => item.NeedsProgressAnimation)) _notificationProgressTimer?.Stop();
        SyncFrameDemand();
    }

    private void OnProgressTick(object? sender, EventArgs args)
    {
        if (PresentationPaused || ReducesMotion || _disposed) { _notificationProgressTimer?.Stop(); return; }
        if (!DrawProgress()) _notificationProgressTimer?.Stop();
    }

    private bool DrawProgress()
    {
        double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        bool active = false;
        foreach (var item in _notifications)
        {
            if (!item.NeedsProgressAnimation) continue;
            active = true;
            item.TickProgress(now);
        }
        if (active && _progressFrames < long.MaxValue) _progressFrames++;
        return active;
    }

    internal UiNotificationCorner NotificationPosition { get; private set; } = UiNotificationCorner.TopLeft;
    private bool NotificationsAtBottom => NotificationPosition is UiNotificationCorner.BottomLeft or UiNotificationCorner.BottomRight;

    private void InitializeNotifications()
    {
        _notificationOverlay = new ScrollView
        {
            ZIndex = 90, IsVisible = false, WidthRequest = 350,
            VerticalScrollBarVisibility = ScrollBarVisibility.Default,
            Content = _notificationCards,
            SafeAreaEdges = Microsoft.Maui.SafeAreaEdges.All
        };
        if (SplitFlow)
        {
            _compactOverlay = new ScrollView
            {
                ZIndex = 89, IsVisible = false, WidthRequest = 64,
                HorizontalOptions = LayoutOptions.End,
                VerticalScrollBarVisibility = ScrollBarVisibility.Default,
                Content = _compactCards, SafeAreaEdges = Microsoft.Maui.SafeAreaEdges.All
            };
            _clearCompleted = Style.Button("×");
            _clearCompleted.WidthRequest = 52;
            _clearCompleted.MinimumHeightRequest = 36;
            _clearCompleted.HorizontalOptions = LayoutOptions.End;
            SemanticProperties.SetDescription(_clearCompleted, Style.ClearCompleted);
            ToolTipProperties.SetText(_clearCompleted, Style.ClearCompleted);
            _clearCompleted.Clicked += (_, _) =>
            {
                foreach (var item in _notifications.Where(n => n.IsMiniature && !n.IsRunning).ToArray())
                    RemoveNotification(item);
            };
            _host.Add(_compactOverlay);
            _flightLayer = new AbsoluteLayout { ZIndex = 91, IsVisible = false, InputTransparent = true, CascadeInputTransparent = true };
            _host.Add(_flightLayer);
        }
        _host.Add(_notificationOverlay);
        ApplyNotificationPosition();
        _host.SizeChanged += OnSizeChanged;
    }

    /// <summary>Moves the existing stack to another corner.</summary>
    public void SetNotificationPosition(UiNotificationCorner position)
    {
        if (!Enum.IsDefined(position)) position = UiNotificationCorner.TopLeft;
        if (NotificationPosition == position) return;
        NotificationPosition = position;
        // Reorder existing cards only when the corner changes. Jobs and their
        // collapsed state stay alive; progress callbacks keep the same card.
        foreach (var item in _notifications.Where(n => n.Removing).ToArray()) RemoveCard(item);
        _notificationCards.Children.Clear();
        _compactCards.Children.Clear();
        // Insertion is at the top for top-aligned stacks and at the bottom
        // for bottom-aligned stacks; reverse once to keep the newest nearest the edge.
        IEnumerable<UiNotification> ordered = _notifications.AsEnumerable().Reverse();
        foreach (var item in ordered)
        {
            item.SetCorner(position);
            PlaceCard(item);
        }
        ApplyNotificationPosition();
        if (_notifications.Count > 0) RevealNotification(_notifications[0]);
    }

    private void ApplyNotificationPosition()
    {
        if (_notificationOverlay is not { } host) return;
        bool right = NotificationPosition is UiNotificationCorner.TopRight or UiNotificationCorner.BottomRight;
        host.HorizontalOptions = right ? LayoutOptions.End : LayoutOptions.Start;
        host.VerticalOptions = NotificationsAtBottom ? LayoutOptions.End : LayoutOptions.Start;
        double top = _topInset();
        _effectiveTopInset = double.IsFinite(top) ? Math.Max(0, top) : 0;
        host.Margin = new Thickness(12, _effectiveTopInset + 8, 12, 8);
        if (_compactOverlay is { } compact)
        {
            compact.VerticalOptions = host.VerticalOptions;
            compact.Margin = new Thickness(0, _effectiveTopInset + 8, _compactRightInset, 8);
        }
        UpdateNotificationBounds();
    }

    private void UpdateNotificationBounds()
    {
        if (_notificationOverlay is not { } host || _host.Width <= 0 || _host.Height <= 0) return;
        bool bothVisible = _compactOverlay?.IsVisible == true && host.IsVisible;
        double maxWidth = !SplitFlow && _notifications.Count > 0 && _notifications.All(n => n.IsMiniature) ? 64 : 350;
        var bounds = UiNotificationBounds.Measure(_host.Width, _host.Height, _effectiveTopInset, _compactRightInset, bothVisible, maxWidth);
        host.Margin = new Thickness(12, _effectiveTopInset + 8, bounds.CardRightInset, 8);
        host.WidthRequest = bounds.CardWidth;
        host.MaximumHeightRequest = bounds.CardHeight;
        if (_compactOverlay is { } compact)
        {
            compact.VerticalOptions = (NotificationsAtBottom ^ bounds.SeparateVertically) ? LayoutOptions.End : LayoutOptions.Start;
            compact.WidthRequest = bounds.RailWidth;
            compact.MaximumHeightRequest = bounds.RailHeight;
            compact.Margin = new Thickness(0, _effectiveTopInset + 8, bounds.RailRightInset, 8);
        }
    }

    /// <summary>Enables sampling and controls for jobs explicitly registered with this host.</summary>
    public UiJobNotificationAdapter ObserveJobs(UiJobNotificationOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _jobs ??= new(this, options ?? new(), PresentationPaused);
    }

    /// <summary>Shows a message or progress task. Throws if admission is refused; use TryShowNotification for bounded bursts.</summary>
    public UiNotification ShowNotification(string title, string message, bool running = false) =>
        TryShowNotification(title, message, out var item, running) ? item
            : throw new InvalidOperationException("Notification capacity or priority policy refused the card.");

    /// <summary>Attempts to admit a card. Active operations are never evicted to make room.</summary>
    /// <remarks>Priority affects completed retention, not resource scheduling. A refused card creates no visual tree.</remarks>
    public bool TryShowNotification(string title, string message, [NotNullWhen(true)] out UiNotification? notification,
        bool running = false, UiNotificationPriority priority = UiNotificationPriority.Normal)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(message);
        if (!Enum.IsDefined(priority)) throw new ArgumentOutOfRangeException(nameof(priority));
        notification = null;
        if (running ? _notifications.Count(item => item.IsRunning) >= Style.Policy.MaximumRunning
            : _notifications.Count(item => !item.IsRunning && !item.Retained) >= Style.Policy.MaximumTransient &&
              !_notifications.Any(item => !item.IsRunning && !item.Retained && (int)item.Priority <= (int)priority))
        {
            if (_rejected < long.MaxValue) _rejected++;
            return false;
        }

        var item = new UiNotification(this, title, message, running, priority);
        _notifications.Insert(0, item);
        try
        {
            PlaceCard(item);
            item.AnimateEntrance();
            if (!running) NotificationCompleted(item);
            else item.ScheduleExpiry();
            RevealNotification(item);
            notification = item;
            return true;
        }
        catch (Exception failure)
        {
            try { RemoveCard(item); }
            catch (Exception cleanup) { throw new AggregateException(failure, cleanup).Flatten(); }
            throw;
        }
    }

    /// <summary>Appends an event to a live transient card with the same explicit key, or admits a new card.</summary>
    /// <remarks>Use on the owning UI thread. Keys are ordinal and scoped to this host, not inferred from titles.
    /// Each call represents one event (including repeated item text). The newest title is used, priority can
    /// only increase, and the expiry is restarted subject to hover and presentation pause. A closing card is
    /// never revived. Only the configured number of recent lines is retained; this is not a durable event log.</remarks>
    public bool TryAppendNotification(string key, string title, string item,
        [NotNullWhen(true)] out UiNotification? notification,
        UiNotificationPriority priority = UiNotificationPriority.Normal)
    {
        ValidateAccumulationRequest(key, title, priority);
        ArgumentException.ThrowIfNullOrWhiteSpace(item);
        return TryAppendCore(key, title, new ReadOnlySpan<string>(in item), 1, out notification, priority);
    }

    /// <summary>Appends a batch of events to a live transient card and refreshes the card once.</summary>
    /// <param name="key">The case-sensitive group key within this host.</param>
    /// <param name="title">The title displayed with the accumulated count.</param>
    /// <param name="recentItems">The most recent display lines in event order, oldest first.</param>
    /// <param name="eventCount">The total number of events in the batch, including any omitted prefix.</param>
    /// <param name="notification">The admitted or updated card.</param>
    /// <param name="priority">The minimum priority of the resulting card.</param>
    /// <returns>Whether the host admitted the batch.</returns>
    /// <remarks>Call on the owning UI thread. Supply at least one display line. The host reads only the tail
    /// needed for the preview. If the batch omits any older lines, those events still count toward the total.</remarks>
    public bool TryAppendNotificationBatch(string key, string title, ReadOnlySpan<string> recentItems, int eventCount,
        [NotNullWhen(true)] out UiNotification? notification,
        UiNotificationPriority priority = UiNotificationPriority.Normal)
    {
        ValidateAccumulationRequest(key, title, priority);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventCount);
        if (recentItems.IsEmpty || recentItems.Length > eventCount)
            throw new ArgumentException("Supply at least one recent line and at most one per event.", nameof(recentItems));

        var preview = recentItems[^Math.Min(recentItems.Length, Style.Policy.MaximumAccumulatedItems)..];
        foreach (string line in preview)
            if (string.IsNullOrWhiteSpace(line))
                throw new ArgumentException("Preview lines cannot be blank.", nameof(recentItems));
        return TryAppendCore(key, title, preview, eventCount, out notification, priority);
    }

    private void ValidateAccumulationRequest(string key, string title, UiNotificationPriority priority)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (!Enum.IsDefined(priority)) throw new ArgumentOutOfRangeException(nameof(priority));
    }

    private bool TryAppendCore(string key, string title, ReadOnlySpan<string> preview, int eventCount,
        [NotNullWhen(true)] out UiNotification? notification, UiNotificationPriority priority)
    {
        notification = null;
        // The number of candidates is already bounded by the host policy. Keeping
        // the key on its card avoids a separate registry retaining dismissed cards.
        foreach (var existing in _notifications)
        {
            if (existing.IsDismissed || existing.Accumulation is not { } batch ||
                !string.Equals(batch.Key, key, StringComparison.Ordinal)) continue;
            batch.Append(preview, eventCount);
            existing.RefreshAccumulation(batch.FormatTitle(title), batch.FormatMessage(), priority);
            notification = existing;
            return true;
        }

        var accumulation = new NotificationAccumulation(key, Style.Policy.MaximumAccumulatedItems);
        accumulation.Append(preview, eventCount);
        if (!TryShowNotification(accumulation.FormatTitle(title), accumulation.FormatMessage(),
            out var created, priority: priority)) return false;
        created.Accumulation = accumulation;
        notification = created;
        return true;
    }

    /// <summary>Positions the compact operation rail inside the window's reserved right-hand zone.</summary>
    public void SetCompactRailInset(double rightInset)
    {
        if (!SplitFlow || !double.IsFinite(rightInset)) return;
        rightInset = Math.Max(0, rightInset);
        if (_compactRightInset == rightInset) return;
        _compactRightInset = rightInset;
        UpdateNotificationBounds();
    }

    internal void PlaceCard(UiNotification item)
    {
        if (!_notifications.Contains(item) || item.Removed) return;
        var target = SplitFlow && item.IsMiniature ? _compactCards : _notificationCards;
        if (!ReferenceEquals(item.Card.Parent, target))
        {
            _notificationCards.Children.Remove(item.Card);
            _compactCards.Children.Remove(item.Card);
            _flightLayer?.Children.Remove(item.Card);
            if (NotificationsAtBottom)
            {
                int clearIndex = _clearCompleted is { } clear ? target.Children.IndexOf(clear) : -1;
                if (clearIndex >= 0) target.Children.Insert(clearIndex, item.Card);
                else target.Children.Add(item.Card);
            }
            else target.Children.Insert(0, item.Card);
        }
        RefreshNotificationLayout();
    }

    // Fly outside the clipping scroll views. The card is still the same
    // instance and never participates in measurement of the player content.
    internal double? BeginFlight(UiNotification item, bool towardsRight, bool removing)
    {
        if (_flightLayer is not { } layer || _host.Width <= 0 || item.Card.Width <= 0 || item.Card.Height <= 0) return null;
        var card = item.Card;
        Rect bounds;
        if (ReferenceEquals(card.Parent, layer)) bounds = AbsoluteLayout.GetLayoutBounds(card);
        else
        {
            var stack = item.IsMiniature ? _compactCards : _notificationCards;
            var scroll = item.IsMiniature ? _compactOverlay : _notificationOverlay;
            if (scroll is null || !ReferenceEquals(card.Parent, stack)) return null;
            bounds = new Rect(scroll.X + stack.X + card.X - scroll.ScrollX,
                scroll.Y + stack.Y + card.Y - scroll.ScrollY, card.Width, card.Height);
            if (!double.IsFinite(bounds.X) || !double.IsFinite(bounds.Y)) return null;
            stack.Children.Remove(card);
            AbsoluteLayout.SetLayoutFlags(card, AbsoluteLayoutFlags.None);
            AbsoluteLayout.SetLayoutBounds(card, bounds);
            layer.Children.Add(card);
            card.AnchorX = card.AnchorY = .5;
            RefreshNotificationLayout();
        }
        bool bothVisible = towardsRight ? _notificationCards.Children.Count > 0 : _compactCards.Children.OfType<Border>().Any();
        var target = UiNotificationBounds.Measure(_host.Width, _host.Height, _effectiveTopInset, _compactRightInset, bothVisible, 350);
        double destination = removing ? (towardsRight ? _host.Width + bounds.Width / 2 + 12 : -bounds.Width / 2 - 12) :
            towardsRight ? _host.Width - target.RailRightInset - Math.Min(26, target.RailWidth / 2) :
            NotificationPosition is UiNotificationCorner.TopRight or UiNotificationCorner.BottomRight
                ? _host.Width - target.CardWidth / 2 - target.CardRightInset : target.CardWidth / 2 + 12;
        return destination - (bounds.X + bounds.Width / 2);
    }

    internal void RefreshNotificationLayout()
    {
        if (SplitFlow)
        {
            if (_flightLayer is { } layer) layer.IsVisible = layer.Children.Count > 0;
            if (_clearCompleted is { } clear)
            {
                bool needed = _notifications.Any(n => n.IsMiniature && !n.IsRunning && !n.Removing);
                if (needed && !_compactCards.Children.Contains(clear))
                    _compactCards.Children.Add(clear);
                else if (!needed) _compactCards.Children.Remove(clear);
            }
            if (_compactOverlay is { } compact)
                compact.IsVisible = _compactCards.Children.Count > 0;
            if (_notificationOverlay is { } overlay)
                overlay.IsVisible = _notificationCards.Children.Count > 0;
        }
        else if (_notificationOverlay is { } overlay) overlay.IsVisible = _notifications.Count > 0;
        UpdateNotificationBounds();
    }

    internal void RevealNotification(UiNotification item)
    {
        if (_disposed || PresentationPaused || item.Removed || item.Removing) return;
        _revealPending = item;
        if (_revealScheduled) return;
        _revealScheduled = true;
        try
        {
            if (!Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(20), RevealLatest))
                _revealScheduled = false;
        }
        catch (Exception failure)
        {
            _revealScheduled = false;
            ReportError("notification.reveal", failure);
        }
        if (!_revealScheduled) _revealPending = null;
    }

    // One queued or in-flight reveal per host. A burst only replaces the pending target.
    private async void RevealLatest()
    {
        var item = _revealPending;
        _revealPending = null;
        try
        {
            if (_disposed || PresentationPaused || item is null || item.Removed || item.Removing) return;
            var host = SplitFlow && item.IsMiniature ? _compactOverlay : _notificationOverlay;
            if (host is not null) await host.ScrollToAsync(item.Card, ScrollToPosition.MakeVisible, false);
        }
        catch (Exception failure) { ReportError("notification.reveal", failure); }
        finally
        {
            _revealScheduled = false;
            if (_revealPending is { } next) RevealNotification(next);
        }
    }

    internal void NotificationCompleted(UiNotification item)
    {
        if (SplitFlow && item.WasOperation)
        {
            _notifications.Remove(item);
            _notifications.Insert(0, item);
        }
        TrimCompleted(retained: false, Style.Policy.MaximumTransient);
        TrimCompleted(retained: true, SplitFlow ? Style.Policy.MaximumRetained : Style.Policy.MaximumRetainedWithoutRail);
        if (!item.Removed) item.ScheduleExpiry();
        RefreshProgressDemand();
    }

    private void TrimCompleted(bool retained, int limit)
    {
        // Stable ordering retains the newest among cards of equal priority.
        foreach (var old in _notifications.Where(n => !n.IsRunning && n.Retained == retained)
            .OrderByDescending(n => n.Priority).Skip(limit).ToArray())
        {
            if (_evicted < long.MaxValue) _evicted++;
            RemoveCard(old);
        }
    }

    internal void RemoveNotification(UiNotification item)
    {
        if (item.Removed || item.Removing || item.IsRunning) return;
        item.AnimateExit(() => RemoveCard(item));
    }

    internal void RemoveCard(UiNotification item)
    {
        if (item.Removed) return;
        item.Removed = true;
        if (ReferenceEquals(_revealPending, item)) _revealPending = null;
        item.ReleaseActions();
        item.CancelMotions();
        _notifications.Remove(item);
        _notificationCards.Children.Remove(item.Card);
        _compactCards.Children.Remove(item.Card);
        _flightLayer?.Children.Remove(item.Card);
        RefreshNotificationLayout();
        RefreshProgressDemand();
    }

    /// <summary>Extra top inset, such as a title bar, may change while the window remains open.</summary>
    public void RefreshInsets() => ApplyNotificationPosition();

    /// <summary>Removes every notification and cancels its visual timers.</summary>
    public void ClearNotifications()
    {
        _revealPending = null;
        _jobs?.Clear();
        foreach (var item in _notifications.ToArray()) RemoveCard(item);
        _notificationProgressTimer?.Stop();
        _motions.Clear();
        SyncFrameDemand();
    }
    /// <summary>Removes the overlay and detaches its lifetime callbacks.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _jobs?.Dispose();
        ClearNotifications();
        if (_notificationProgressTimer is { } timer)
        {
            timer.Tick -= OnProgressTick;
            _notificationProgressTimer = null;
        }
        _host.SizeChanged -= OnSizeChanged;
        _host.Loaded -= OnLoaded;
        _host.Unloaded -= OnUnloaded;
        if (_notificationOverlay is { } overlay) _host.Children.Remove(overlay);
        _notificationOverlay = null;
        if (_compactOverlay is { } compact) _host.Children.Remove(compact);
        _compactOverlay = null;
        if (_flightLayer is { } layer) _host.Children.Remove(layer);
        _flightLayer = null;
    }
}
