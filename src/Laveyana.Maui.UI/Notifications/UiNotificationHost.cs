using Microsoft.Maui.Dispatching;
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
        IEnumerable<UiNotification> ordered = NotificationsAtBottom ? _notifications.AsEnumerable().Reverse() : _notifications;
        foreach (var item in ordered)
        {
            item.SetCorner(position);
            _notificationCards.Children.Add(item.Card);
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
        UpdateNotificationBounds();
    }

    private void UpdateNotificationBounds()
    {
        if (_notificationOverlay is not { } host || _host.Width <= 0 || _host.Height <= 0) return;
        host.WidthRequest = Math.Min(_notifications.Count > 0 && _notifications.All(n => n.IsMiniature) ? 64 : 350,
            Math.Max(1, _host.Width - 24));
        host.MaximumHeightRequest = Math.Max(1, _host.Height - _topInset() - 16);
    }

    /// <summary>Shows a message or progress task and returns its UI-thread-owned handle.</summary>
    public UiNotification ShowNotification(string title, string message, bool running = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var item = new UiNotification(this, title, message, running);
        _notifications.Insert(0, item);
        if (NotificationsAtBottom) _notificationCards.Children.Add(item.Card);
        else _notificationCards.Children.Insert(0, item.Card);
        if (_notificationOverlay is not null) _notificationOverlay.IsVisible = true;
        RefreshNotificationLayout();
        item.AnimateEntrance();
        RevealNotification(item);
        if (!running) NotificationCompleted(item);
        else item.ScheduleExpiry();
        return item;
    }

    internal void RefreshNotificationLayout() => UpdateNotificationBounds();

    internal void RevealNotification(UiNotification item)
    {
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(20), async () =>
        {
            if (item.Removed || item.Removing || _notificationOverlay is not { } host) return;
            try { await host.ScrollToAsync(item.Card, ScrollToPosition.MakeVisible, false); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        });
    }

    internal void NotificationCompleted(UiNotification item)
    {
        // Evictions are immediate to bound the number of live views even
        // during a burst. User dismissals and expiry use the exit motion.
        foreach (var old in _notifications.Where(n => !n.IsRunning && !n.Retained).Skip(4).ToArray())
            RemoveCard(old);
        foreach (var old in _notifications.Where(n => !n.IsRunning && n.Retained).Skip(3).ToArray())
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
        if (_notificationOverlay is not null) _notificationOverlay.IsVisible = _notifications.Count > 0;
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
    }
}
