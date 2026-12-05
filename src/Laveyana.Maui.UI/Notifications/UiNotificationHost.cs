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
    internal UiNotificationStyle Style { get; }
    internal IDispatcher Dispatcher => _host.Dispatcher;

    /// <summary>Attaches a notification overlay to the provided grid. Use the same UI thread for all operations.</summary>
    public UiNotificationHost(Grid host, UiNotificationStyle? style = null, Func<double>? topInset = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        Style = style ?? new();
        _topInset = topInset ?? (() => 0);
        InitializeNotifications();
        _host.Loaded += OnLoaded;
        _host.Unloaded += OnUnloaded;
    }

    private void OnSizeChanged(object? sender, EventArgs args) => UpdateNotificationBounds();

    private void OnLoaded(object? sender, EventArgs args)
    {
        _suspended = false;
        if (_notifications.Any(item => item.NeedsProgressAnimation)) EnsureNotificationProgressTimer();
        SyncFrameDemand();
    }

    private void OnUnloaded(object? sender, EventArgs args)
    {
        _suspended = true;
        _notificationProgressTimer?.Stop();
        FinishDisplayMotion();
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
        if (_disposed || _suspended) return;
        if (_onFrameDemandChanged is not null)
        {
            SyncFrameDemand();
            return;
        }
        if (_notificationProgressTimer is null)
        {
            _notificationProgressTimer = Dispatcher.CreateTimer();
            _notificationProgressTimer.Interval = TimeSpan.FromMilliseconds(33);
            _notificationProgressTimer.Tick += (_, _) =>
            {
                double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
                bool active = false;
                foreach (var item in _notifications)
                {
                    if (!item.NeedsProgressAnimation) continue;
                    active = true;
                    item.TickProgress(now);
                }
                if (!active) _notificationProgressTimer.Stop();
            };
        }
        if (!_notificationProgressTimer.IsRunning) _notificationProgressTimer.Start();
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
        host.Margin = new Thickness(12, _topInset() + 8, 12, 8);
        if (_compactOverlay is { } compact)
        {
            compact.VerticalOptions = host.VerticalOptions;
            compact.Margin = new Thickness(0, _topInset() + 8, _compactRightInset, 8);
        }
        UpdateNotificationBounds();
    }

    private void UpdateNotificationBounds()
    {
        if (_notificationOverlay is not { } host || _host.Width <= 0 || _host.Height <= 0) return;
        double compactInset = Math.Clamp(_compactRightInset, 0, Math.Max(0, _host.Width - 64));
        double height = Math.Max(1, _host.Height - _topInset() - 16);
        bool hasCompact = SplitFlow && _notifications.Any(n => n.IsMiniature);
        bool right = NotificationPosition is UiNotificationCorner.TopRight or UiNotificationCorner.BottomRight;
        double rightInset = hasCompact && right && _host.Width >= 440 ? compactInset + 72 : 12;
        host.Margin = new Thickness(12, _topInset() + 8, rightInset, 8);
        host.WidthRequest = Math.Min(!SplitFlow && _notifications.Count > 0 && _notifications.All(n => n.IsMiniature) ? 64 : 350,
            Math.Max(1, _host.Width - 12 - rightInset));
        host.MaximumHeightRequest = height;
        if (_compactOverlay is { } compact)
        {
            compact.MaximumHeightRequest = height;
            compact.Margin = new Thickness(0, _topInset() + 8, compactInset, 8);
        }
    }

    /// <summary>Shows a message or progress task and returns its UI-thread-owned handle.</summary>
    public UiNotification ShowNotification(string title, string message, bool running = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var item = new UiNotification(this, title, message, running);
        _notifications.Insert(0, item);
        PlaceCard(item);
        RefreshNotificationLayout();
        item.AnimateEntrance();
        RevealNotification(item);
        if (!running) NotificationCompleted(item);
        else item.ScheduleExpiry();
        return item;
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
        double inset = Math.Clamp(_compactRightInset, 0, Math.Max(0, _host.Width - 64));
        double expandedInset = NotificationPosition is UiNotificationCorner.TopRight or UiNotificationCorner.BottomRight && _host.Width >= 440 ? inset + 72 : 12;
        double expandedWidth = Math.Min(350, Math.Max(1, _host.Width - 12 - expandedInset));
        double destination = removing ? (towardsRight ? _host.Width + bounds.Width / 2 + 12 : -bounds.Width / 2 - 12) :
            towardsRight ? _host.Width - inset - 26 :
            NotificationPosition is UiNotificationCorner.TopRight or UiNotificationCorner.BottomRight
                ? _host.Width - expandedWidth / 2 - expandedInset : expandedWidth / 2 + 12;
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
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(20), async () =>
        {
            if (item.Removed || item.Removing) return;
            var host = SplitFlow && item.IsMiniature ? _compactOverlay : _notificationOverlay;
            if (host is null) return;
            try { await host.ScrollToAsync(item.Card, ScrollToPosition.MakeVisible, false); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        });
    }

    internal void NotificationCompleted(UiNotification item)
    {
        // Evictions are immediate to bound the number of live views even
        // during a burst. User dismissals and expiry use the exit motion.
        if (SplitFlow && item.WasOperation)
        {
            _notifications.Remove(item);
            _notifications.Insert(0, item);
        }
        foreach (var old in _notifications.Where(n => !n.IsRunning && !n.Retained).Skip(4).ToArray())
            RemoveCard(old);
        foreach (var old in _notifications.Where(n => !n.IsRunning && n.Retained).Skip(SplitFlow ? 8 : 3).ToArray())
            RemoveCard(old);
        item.ScheduleExpiry();
        SyncFrameDemand();
    }

    internal void RemoveNotification(UiNotification item)
    {
        if (item.Removed || item.Removing || item.IsRunning) return;
        item.AnimateExit(() => RemoveCard(item));
    }

    private void RemoveCard(UiNotification item)
    {
        if (item.Removed) return;
        item.Removed = true;
        item.CancelMotions();
        _notifications.Remove(item);
        _notificationCards.Children.Remove(item.Card);
        _compactCards.Children.Remove(item.Card);
        _flightLayer?.Children.Remove(item.Card);
        RefreshNotificationLayout();
        SyncFrameDemand();
    }

    /// <summary>Extra top inset, such as a title bar, may change while the window remains open.</summary>
    public void RefreshInsets() => ApplyNotificationPosition();

    /// <summary>Removes every notification and cancels its visual timers.</summary>
    public void ClearNotifications()
    {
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
        ClearNotifications();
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
