using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Dispatching;
using System.Diagnostics;

using Laveyana.Maui.UI.Graphics;

namespace Laveyana.Maui.UI.Notifications;

/// <summary>A labeled action owned by the application.</summary>
/// <param name="Text">Text shown on the button.</param>
/// <param name="Invoke">Action invoked from the UI thread.</param>
public sealed record UiNotificationAction(string Text, Action Invoke);

/// <summary>Terminal result of a background operation.</summary>
public enum UiNotificationOutcome
{
    /// <summary>Operation succeeded.</summary>
    Succeeded,
    /// <summary>Operation failed.</summary>
    Failed,
    /// <summary>Operation was cancelled.</summary>
    Cancelled,
    /// <summary>Operation finished with warnings.</summary>
    Warning
}

/// <summary>UI-thread-owned card. Collapsing only hides details, not the operation.</summary>
public sealed class UiNotification
{
    private const string DetailMotion = "Laveyana.Notification.Detail";
    private const string CardMotion = "Laveyana.Notification.Card";
    private readonly UiNotificationHost _owner;
    private readonly Label _title;
    private readonly Label _message;
    private readonly Label _percent;
    private readonly GraphicsView _progress = new() { HeightRequest = 7, IsVisible = false, InputTransparent = true };
    private readonly GraphicsView _ring = new() { InputTransparent = true };
    private readonly Button _edgeButton = new()
    {
        BackgroundColor = Colors.Transparent,
        BorderWidth = 0, BorderColor = Colors.Transparent, CornerRadius = 12
    };
    private readonly Button _minimize;
    private readonly Grid _mini = new() { IsVisible = false };
    private readonly Grid _shell = new();
    private readonly UiProgressDrawable _barDrawing, _ringDrawing;
    private double _targetProgress, _displayProgress, _progressFrom, _progressStarted;
    private bool _hasProgress, _miniature, _hovering, _waiting;
    private UiNotificationOutcome _outcome;
    internal bool WasOperation { get; }
    private IDispatcherTimer? _expiry;
    internal bool IsMiniature => _mini.IsVisible;
    internal bool NeedsProgressAnimation => !_owner.ReducesMotion && !Removed && !Removing && IsRunning && _hasProgress;
    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private readonly VerticalStackLayout _actions = new() { Spacing = 4 };
    private (UiNotificationAction Action, Button Button)[] _boundActions = [];
    private EventHandler? _onActionClicked;
    private readonly Button _dismiss;
    private readonly Button _collapse;
    private readonly Grid _details = new() { IsClippedToBounds = true };
    private readonly VerticalStackLayout _detailContent;
    private readonly VerticalStackLayout _summary;
    private readonly Grid _body;
    private int _actionGeneration, _detailGeneration, _cardGeneration;
    private bool _collapsed, _bottom, _right;
    internal Border Card { get; }
    internal bool Retained { get; private set; }
    internal bool Removed { get; set; }
    internal bool Removing { get; private set; }
    /// <summary>Whether this notification represents an active operation.</summary>
    public bool IsRunning { get; private set; }
    /// <summary>Gets whether dismissal or eviction has started.</summary>
    public bool IsDismissed => Removed || Removing;
    /// <summary>Gets the retention priority of this card.</summary>
    public UiNotificationPriority Priority { get; private set; }
    internal NotificationAccumulation? Accumulation { get; set; }

    /// <summary>Gets the number of events accepted by this accumulating card, or zero for other cards.</summary>
    public long AccumulatedCount => Accumulation?.Count ?? 0;

    internal void RefreshAccumulation(string title, string message, UiNotificationPriority priority)
    {
        if ((int)priority > (int)Priority) Priority = priority;
        if (_title.Text != title) _title.Text = title;
        if (_message.Text != message) _message.Text = message;
        RefreshMiniLabel();
        ScheduleExpiry();
    }

    internal UiNotification(UiNotificationHost owner, string title, string message, bool running,
        UiNotificationPriority priority = UiNotificationPriority.Normal)
    {
        _owner = owner;
        var style = owner.Style;
        _title = style.Label(UiNotificationText.Title);
        _message = style.Label(UiNotificationText.Body);
        _percent = style.Label(UiNotificationText.Progress);
        _minimize = style.Button("−");
        _dismiss = style.Button(style.Dismiss);
        _collapse = style.Button("⌃");
        IsRunning = WasOperation = running;
        Priority = priority;
        _minimize.IsVisible = !owner.SplitFlow || running;
        _title.Text = title;
        _title.LineBreakMode = LineBreakMode.WordWrap;
        _title.VerticalOptions = LayoutOptions.Center;
        _message.Text = message;
        _message.LineBreakMode = LineBreakMode.WordWrap;
        _percent.IsVisible = false;
        _percent.VerticalOptions = LayoutOptions.Center;
        _dismiss.IsVisible = !running;
        CompactButton(_dismiss);
        CompactButton(_collapse);
        _collapse.WidthRequest = 32;
        _collapse.Clicked += (_, _) => SetCollapsed(!_collapsed);
        _dismiss.Clicked += (_, _) => _owner.RemoveNotification(this);
        CompactButton(_minimize);
        _minimize.WidthRequest = 32;
        SemanticProperties.SetDescription(_minimize, style.Minimize);
        ToolTipProperties.SetText(_minimize, style.Minimize);
        _minimize.Clicked += (_, _) => SetMiniature(true);
        _barDrawing = new UiProgressDrawable(() => _percent.TextColor, ring: false);
        _ringDrawing = new UiProgressDrawable(() => _percent.TextColor, ring: true);
        _progress.Drawable = _barDrawing;
        _ring.Drawable = _ringDrawing;
        style.CompactButton?.Invoke(_edgeButton);
        _edgeButton.BackgroundColor = Colors.Transparent;
        _edgeButton.Padding = 0;
        _edgeButton.FontSize = 12;
        _edgeButton.MinimumHeightRequest = 0;
        _edgeButton.MinimumWidthRequest = 0;
        if (style.StyleNativeCompactButton is { } native)
            _edgeButton.HandlerChanged += (_, _) => native(_edgeButton);
        _edgeButton.Clicked += (_, _) =>
        {
            _collapsed = false;
            SetMiniature(false);
            UpdateCollapseGlyph();
        };
        _mini.Add(_ring);
        _mini.Add(_edgeButton);
        var header = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto)],
            ColumnSpacing = 5
        };
        header.Add(_title);
        header.Add(_percent, 1);
        header.Add(_collapse, 2);
        header.Add(_minimize, 3);
        _summary = new VerticalStackLayout { Spacing = 5, Children = { header, _progress } };
        _detailContent = new VerticalStackLayout { Spacing = 6, Padding = new Thickness(0, 5), Children = { _message, _actions, _dismiss } };
        _details.Add(_detailContent);
        _body = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)] };
        _body.Add(_summary);
        _body.Add(_details, row: 1);
        Card = new Border { StrokeThickness = 1, Padding = 12 };
        _shell.Add(_body);
        _shell.Add(_mini);
        style.Card(Card, _shell);
        Card.StrokeShape = new RoundRectangle { CornerRadius = 12 };
        if (owner.SplitFlow)
        {
            var pointer = new PointerGestureRecognizer();
            pointer.PointerEntered += (_, _) => { _hovering = true; _expiry?.Stop(); };
            pointer.PointerExited += (_, _) => { _hovering = false; ScheduleExpiry(); };
            Card.GestureRecognizers.Add(pointer);
        }
        RefreshMiniLabel();
        SetCorner(owner.NotificationPosition);
    }

    private static void CompactButton(Button button)
    {
        button.MinimumHeightRequest = 30;
        button.Padding = new Thickness(6, 3);
    }

    internal void SetCorner(UiNotificationCorner position)
    {
        _bottom = position is UiNotificationCorner.BottomLeft or UiNotificationCorner.BottomRight;
        _right = position is UiNotificationCorner.TopRight or UiNotificationCorner.BottomRight;
        // Keep the compact header at the anchored edge, with details growing
        // into the available window instead of towards the window border.
        Grid.SetRow(_summary, _bottom ? 1 : 0);
        Grid.SetRow(_details, _bottom ? 0 : 1);
        Card.AnchorX = _right ? 1 : 0;
        Card.AnchorY = _bottom ? 1 : 0;
        _details.AnchorY = _bottom ? 1 : 0;
        Card.HorizontalOptions = _right ? LayoutOptions.End : LayoutOptions.Start;
        _minimize.Text = _owner.SplitFlow || _right ? "›" : "‹";
        UpdateCollapseGlyph();
        FinishDetailMotion();
        if (!Removing)
        {
            ++_cardGeneration;
            _owner.AbortMotion(Card, CardMotion);
            ApplyMiniLayout();
            ResetCardTransform();
            Card.InputTransparent = false;
        }
    }

    private void RefreshMiniLabel()
    {
        _edgeButton.Text = IsRunning && _waiting ? "Ⅱ" :
            IsRunning && _hasProgress ? $"{_targetProgress:P0}" :
            IsRunning ? "…" : _owner.SplitFlow && WasOperation ? UiNotificationFlowPolicy.ResultGlyph(_outcome) : Retained ? "↗" : "i";
        string description = _title.Text + " — " + _message.Text +
            (_hasProgress ? $" · {_targetProgress:P0}" : "") + ". " + _owner.Style.Expand;
        SemanticProperties.SetDescription(_edgeButton, description);
        ToolTipProperties.SetText(_edgeButton, description);
    }

    internal void SuspendExpiry() => _expiry?.Stop();

    internal void ScheduleExpiry()
    {
        _expiry?.Stop();
        if (_owner.PresentationPaused || Removed || Removing || _hovering || _miniature && (IsRunning || Retained)) return;
        if (_expiry is null)
        {
            _expiry = _owner.Dispatcher.CreateTimer();
            _expiry.IsRepeating = false;
            _expiry.Tick += OnExpiry;
        }
        _expiry.Interval = TimeSpan.FromSeconds(IsRunning || Retained
            ? _owner.PinnedNotificationSeconds : _owner.TransientNotificationSeconds);
        _expiry.Start();
    }

    private void OnExpiry(object? sender, EventArgs args)
    {
        if (_owner.PresentationPaused || Removed || Removing || _hovering) return;
        if (IsRunning || Retained) SetMiniature(true);
        else _owner.RemoveNotification(this);
    }

    private void SetMiniature(bool miniature)
    {
        if (Removed || Removing || miniature == _miniature ||
            miniature && !UiNotificationFlowPolicy.CanMinimize(_owner.SplitFlow, WasOperation, Retained)) return;
        _hovering = false;
        _expiry?.Stop();
        _miniature = miniature;
        int generation = ++_cardGeneration;
        _owner.AbortMotion(Card, CardMotion);
        FinishDetailMotion();
        Card.InputTransparent = true;
        // Shrink towards the selected edge, swap layout at the compact
        // endpoint, and ease the new representation into place.
        double scale = Card.Scale, opacity = Card.Opacity;
        double startX = Card.TranslationX;
        double travel = _owner.BeginFlight(this, miniature, removing: false) ??
            (_owner.SplitFlow ? Math.Max(52, Card.Width) * (miniature ? 1 : -1) : 0);
        double target = Math.Clamp(52 / Math.Max(52, Card.Width), .15, 1);
        bool swapped = false;
        _owner.AnimateMotion(Card, CardMotion, 290, Easing.Linear, t =>
        {
            if (generation != _cardGeneration || Removed) return;
            if (t < .5)
            {
                double f = Math.Pow(t * 2, 3);
                Card.Scale = scale + (target - scale) * f;
                Card.Opacity = opacity + (.15 - opacity) * f;
                if (_owner.SplitFlow) Card.TranslationX = startX + (travel - startX) * f;
                return;
            }
            if (!swapped)
            {
                swapped = true;
                ApplyMiniLayout();
            }
            double open = 1 - Math.Pow(1 - (t - .5) * 2, 3);
            if (_owner.SplitFlow) Card.TranslationX = -Math.Sign(travel) * 20 * (1 - open);
            Card.Scale = .85 + .15 * open;
            Card.Opacity = .15 + .85 * open;
        },
            () =>
            {
                if (generation != _cardGeneration || Removed) return;
                if (!swapped) ApplyMiniLayout();
                ResetCardTransform();
                Card.InputTransparent = false;
                _owner.RevealNotification(this);
            });
        ScheduleExpiry();
    }

    private void ApplyMiniLayout()
    {
        _body.IsVisible = !_miniature;
        _mini.IsVisible = _miniature;
        Card.Padding = _miniature ? new Thickness(3) : new Thickness(12);
        Card.WidthRequest = _miniature ? 52 : -1;
        Card.HeightRequest = _miniature ? 52 : -1;
        Card.HorizontalOptions = _miniature ? (_owner.SplitFlow || _right ? LayoutOptions.End : LayoutOptions.Start) : LayoutOptions.Fill;
        Card.AnchorX = (_miniature && _owner.SplitFlow) || _right ? 1 : 0;
        Card.AnchorY = _bottom ? 1 : 0;
        Card.StrokeShape = new RoundRectangle { CornerRadius = _miniature ? 15 : 12 };
        RefreshMiniLabel();
        if (_hasProgress) TickProgress(Now);
        _owner.PlaceCard(this);
    }

    internal void TickProgress(double now)
    {
        if (!NeedsProgressAnimation) return;
        double t = Math.Clamp((now - _progressStarted) / .35, 0, 1);
        _displayProgress = _progressFrom + (_targetProgress - _progressFrom) * (1 - Math.Pow(1 - t, 3));
        var drawing = _mini.IsVisible ? _ringDrawing : _barDrawing;
        drawing.Value = _displayProgress;
        drawing.Motion = now % 1.6 / 1.6;
        drawing.Active = true;
        (_mini.IsVisible ? _ring : _progress).Invalidate();
    }

    private void UpdateCollapseGlyph()
    {
        _collapse.Text = _collapsed == _bottom ? "⌃" : "⌄";
        string description = _collapsed ? _owner.Style.ExpandDetails : _owner.Style.CollapseDetails;
        SemanticProperties.SetDescription(_collapse, description);
        ToolTipProperties.SetText(_collapse, description);
    }

    private void SetCollapsed(bool collapsed)
    {
        if (Removed || Removing || _miniature || collapsed == _collapsed) return;
        ScheduleExpiry();
        double from = _details.IsVisible ? Math.Max(0, _details.Height) : 0;
        if (_details.HeightRequest >= 0 && _details.IsVisible) from = _details.HeightRequest;
        _collapsed = collapsed;
        UpdateCollapseGlyph();
        int generation = ++_detailGeneration;
        _owner.AbortMotion(_details, DetailMotion);
        double width = _body.Width;
        if (width <= 0 || !double.IsFinite(width))
        {
            FinishDetailMotion();
            return;
        }
        _details.IsVisible = true;
        _details.InputTransparent = true;
        _details.HeightRequest = -1;
        // Measure the latest content, including progress changes that
        // arrived while collapsed. The clipping wrapper owns the height.
        double natural = ((Microsoft.Maui.IView)_detailContent).Measure(width, double.PositiveInfinity).Height;
        if (!double.IsFinite(natural) || natural <= 0)
        {
            FinishDetailMotion();
            return;
        }
        double to = collapsed ? 0 : natural;
        _details.HeightRequest = from;
        _owner.AnimateMotion(_details, DetailMotion, 220, Easing.CubicInOut, t =>
        {
            if (generation != _detailGeneration || Removed) return;
            double height = Math.Max(0, from + (to - from) * t);
            double fraction = Math.Clamp(height / Math.Max(1, natural), 0, 1);
            _details.HeightRequest = height;
            _detailContent.Opacity = fraction;
            _detailContent.TranslationY = (_bottom ? 1 : -1) * 9 * (1 - fraction);
        },
            () => { if (generation == _detailGeneration && !Removed) FinishDetailMotion(); });
    }

    private void FinishDetailMotion()
    {
        ++_detailGeneration;
        _owner.AbortMotion(_details, DetailMotion);
        _details.IsVisible = !_collapsed;
        _details.HeightRequest = -1;
        _details.InputTransparent = _collapsed;
        _detailContent.Opacity = 1;
        _detailContent.TranslationY = 0;
    }

    internal void AnimateEntrance()
    {
        if (Removed || Removing) return;
        int generation = ++_cardGeneration;
        _owner.AbortMotion(Card, CardMotion);
        Card.Opacity = 0;
        Card.Scale = .96;
        Card.TranslationX = _right ? 42 : -42;
        Card.TranslationY = _bottom ? 16 : -16;
        _owner.AnimateMotion(Card, CardMotion, 260, Easing.CubicOut, t =>
        {
            if (generation != _cardGeneration || Removed) return;
            double rest = 1 - t;
            Card.Opacity = t;
            Card.Scale = .96 + .04 * t;
            Card.TranslationX = (_right ? 42 : -42) * rest;
            Card.TranslationY = (_bottom ? 16 : -16) * rest;
        },
            () => { if (generation == _cardGeneration && !Removed) ResetCardTransform(); });
    }

    internal void AnimateExit(Action finished)
    {
        if (Removing || Removed) return;
        _expiry?.Stop();
        Removing = true;
        Card.InputTransparent = true;
        int generation = ++_cardGeneration;
        _owner.AbortMotion(Card, CardMotion);
        FinishDetailMotion();
        double opacity = Card.Opacity, scale = Card.Scale, x = Card.TranslationX, y = Card.TranslationY;
        double exitX = _owner.BeginFlight(this, IsMiniature, removing: true) ??
            UiNotificationFlowPolicy.ExitDirection(_owner.SplitFlow, IsMiniature, _right) * (Math.Max(52, Card.Width) + 24);
        _owner.AnimateMotion(Card, CardMotion, 180, Easing.CubicIn, t =>
        {
            if (generation != _cardGeneration || Removed) return;
            Card.Opacity = opacity * (1 - t);
            Card.Scale = scale + (.96 - scale) * t;
            Card.TranslationX = x + (exitX - x) * t;
            Card.TranslationY = y + ((_bottom ? 16 : -16) - y) * t;
        },
            () => { if (generation == _cardGeneration && !Removed) finished(); });
    }

    internal void CancelMotions()
    {
        ++_cardGeneration;
        ++_detailGeneration;
        _expiry?.Stop();
        _owner.AbortMotion(Card, CardMotion);
        _owner.AbortMotion(_details, DetailMotion);
        if (_expiry is not null)
        {
            _expiry.Tick -= OnExpiry;
            _expiry = null;
        }
    }

    private void ResetCardTransform()
    {
        Card.Opacity = Card.Scale = 1;
        Card.TranslationX = Card.TranslationY = 0;
    }

    /// <summary>Updates an active notification from the UI thread.</summary>
    public void Update(string message, double? progress = null, IReadOnlyList<UiNotificationAction>? actions = null) =>
        Update(message, progress, actions, waiting: false);

    /// <summary>Updates progress and indicates whether the operation is waiting for input.</summary>
    public void Update(string message, double? progress, IReadOnlyList<UiNotificationAction>? actions, bool waiting)
    {
        if (Removed || Removing || !IsRunning) return;
        bool changed = _message.Text != message || _waiting != waiting;
        if (_message.Text != message) _message.Text = message;
        _waiting = waiting;
        if (progress is { } value && double.IsFinite(value))
        {
            double target = Math.Clamp(value, 0, 1);
            if (!_hasProgress || target != _targetProgress)
            {
                _hasProgress = true;
                _progress.IsVisible = _percent.IsVisible = true;
                _progressFrom = _displayProgress;
                _progressStarted = Now;
                _targetProgress = target;
                string percent = $"{target:P0}";
                if (_percent.Text != percent) _percent.Text = percent;
                if (_owner.ReducesMotion) SettleProgress();
                else _owner.EnsureNotificationProgressTimer();
                changed = true;
            }
        }
        if (changed) RefreshMiniLabel();
        if (actions is not null) SetActions(actions);
    }

    internal void ResetProgress()
    {
        _hasProgress = false;
        _targetProgress = _displayProgress = _progressFrom = 0;
        _progress.IsVisible = _percent.IsVisible = false;
        _ringDrawing.Active = _barDrawing.Active = false;
        _ringDrawing.Value = _barDrawing.Value = 0;
        _ring.Invalidate();
        RefreshMiniLabel();
        _owner.RefreshProgressDemand();
    }

    internal void SettleProgress()
    {
        if (!_hasProgress) return;
        _displayProgress = _progressFrom = _targetProgress;
        _ringDrawing.Value = _barDrawing.Value = _targetProgress;
        _ringDrawing.Active = _barDrawing.Active = false;
        (_mini.IsVisible ? _ring : _progress).Invalidate();
    }

    /// <summary>Finishes the operation and schedules its retention or expiry.</summary>
    public void Complete(string title, string message, IReadOnlyList<UiNotificationAction>? actions = null, bool retain = false) =>
        Complete(title, message, actions, retain, UiNotificationOutcome.Succeeded);

    /// <summary>Finishes an operation with an explicit terminal outcome.</summary>
    public void Complete(string title, string message, IReadOnlyList<UiNotificationAction>? actions, bool retain,
        UiNotificationOutcome outcome)
    {
        if (IsDismissed || !IsRunning) return;
        if (!SetActions(actions ?? []) || !IsRunning) return;
        IsRunning = false;
        _waiting = false;
        Retained = UiNotificationFlowPolicy.RetainResult(_owner.SplitFlow, WasOperation, retain);
        _outcome = outcome;
        if ((outcome is UiNotificationOutcome.Failed or UiNotificationOutcome.Warning) && (int)Priority < (int)UiNotificationPriority.High)
            Priority = UiNotificationPriority.High;
        _hovering = false;
        _title.Text = title;
        _message.Text = message;
        _hasProgress = false;
        _progress.IsVisible = _percent.IsVisible = false;
        _ringDrawing.Active = false;
        _ring.Invalidate();
        _dismiss.IsVisible = true;
        RefreshMiniLabel();
        if (Retained)
        {
            _collapsed = false;
            FinishDetailMotion();
            UpdateCollapseGlyph();
            if (_miniature) SetMiniature(false);
            else if (_owner.SplitFlow && _mini.IsVisible)
            {
                ++_cardGeneration;
                _owner.AbortMotion(Card, CardMotion);
                ApplyMiniLayout();
                ResetCardTransform();
                Card.InputTransparent = false;
            }
        }
        _owner.NotificationCompleted(this);
    }

    private bool SetActions(IReadOnlyList<UiNotificationAction> actions)
    {
        int generation = ++_actionGeneration;
        var current = _boundActions;
        if (current.Length == actions.Count)
        {
            int i = 0;
            while (i < current.Length && current[i].Action == actions[i]) i++;
            if (i == current.Length) return true;
        }
        return RebuildActions(actions, generation);
    }

    private bool RebuildActions(IReadOnlyList<UiNotificationAction> actions, int generation)
    {
        // Build before replacing existing actions so a style factory failure leaves the card usable.
        var snapshot = actions.ToArray();
        var replacement = new (UiNotificationAction Action, Button Button)[snapshot.Length];
        for (int i = 0; i < snapshot.Length; i++)
        {
            var action = snapshot[i];
            var button = _owner.Style.Button(action.Text);
            CompactButton(button);
            button.LineBreakMode = LineBreakMode.WordWrap;
            if (IsDismissed || generation != _actionGeneration) return false;
            replacement[i] = (action, button);
        }

        if (IsDismissed || generation != _actionGeneration) return false;
        ReleaseActions();
        _boundActions = replacement;
        foreach (var (_, button) in replacement)
        {
            button.Clicked += _onActionClicked ??= OnActionClicked;
            _actions.Children.Add(button);
        }
        return !IsDismissed && generation == _actionGeneration;
    }

    internal void ReleaseActions()
    {
        foreach (var (_, button) in _boundActions)
            button.Clicked -= _onActionClicked;
        _boundActions = [];
        _actions.Children.Clear();
    }

    private void OnActionClicked(object? sender, EventArgs args)
    {
        if (IsDismissed) return;
        foreach (var (action, button) in _boundActions)
        {
            if (!ReferenceEquals(button, sender)) continue;
            action.Invoke();
            return;
        }
    }
}
