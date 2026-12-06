using System.ComponentModel;
using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;
using Microsoft.Maui;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;

namespace Laveyana.Maui.UI.Overlays;

/// <summary>Owns the popover and modal stack for one workspace window.</summary>
public sealed class UiOverlayHost
{
    private readonly Grid _root;
    private readonly IUiDispatcher _owner;
    private readonly Action<bool> _setModal;
    private readonly Func<VisualElement, bool> _inWorkspaceModal;
    private readonly Action<VisualElement, bool> _setAppearance;
    private readonly IDisposable _modalInput, _overlayInput;
    private readonly List<Entry> _entries = [];
    private readonly HashSet<VisualElement> _anchorPath = [];
    private bool _changing, _placementSuspended, _placementQueued, _anchorPathsChanged, _disposed;

    internal UiOverlayHost(Grid root, IUiDispatcher owner, UiInputRouter router, Action<bool> setModal,
        Func<VisualElement, bool> inWorkspaceModal, Action<VisualElement, bool> setAppearance)
    {
        (_root, _owner, Router, _setModal, _inWorkspaceModal, _setAppearance) =
            (root, owner, router, setModal, inWorkspaceModal, setAppearance);
        _modalInput = router.Register(UiInputLayer.Modal, (input, _) => Route(input, modal: true));
        _overlayInput = router.Register(UiInputLayer.Overlay, (input, _) => Route(input, modal: false));
        _root.SizeChanged += OnGeometryChanged;
        _root.Unloaded += OnUnloaded;
    }

    internal UiInputRouter Router { get; }
    internal AbsoluteLayout OverlayLayer { get; } = CreateLayer();
    internal AbsoluteLayout ModalLayer { get; } = CreateLayer();

    /// <summary>Shows an unattached view as a popover or modal panel on the window UI thread.</summary>
    public UiOverlaySession Show(View content, UiOverlayOptions? options = null)
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(content);
        options ??= new();
        if (content.Parent is not null) throw new ArgumentException("Overlay content already has a parent.", nameof(content));
        if (options.Anchor is { } anchor && !BelongsTo(anchor, _root, requireVisible: true))
            throw new ArgumentException("The anchor must be visible in this workspace.", nameof(options));
        if (options.InitialFocus is { } initial && !BelongsTo(initial, content))
            throw new ArgumentException("The focus target must belong to the overlay content.", nameof(options));

        var previousFocus = Find(_root, static view => view.IsFocused) ?? options.Anchor;
        bool modalOpen = _entries.Count > 0 && _entries[^1].Plane == ModalLayer;
        var plane = modalOpen || options.IsModal || options.Anchor is { } anchored && _inWorkspaceModal(anchored)
            ? ModalLayer : OverlayLayer;
        var session = new UiOverlaySession(this);
        var entry = new Entry(session, options, plane, content, previousFocus);
        _changing = true;
        try
        {
            _entries.Add(entry);
            if (options.IsModal || options.DismissOnOutsideTap)
            {
                var blocker = new BoxView { Color = options.IsModal && !modalOpen ? Colors.Black.WithAlpha(.26f) : Colors.Transparent };
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) =>
                {
                    if (options.DismissOnOutsideTap && ReferenceEquals(Top, entry))
                        session.Close(UiOverlayCloseReason.OutsideTap);
                };
                blocker.GestureRecognizers.Add(tap);
                entry.Blocker = blocker;
                blocker.ZIndex = (_entries.Count - 1) * 2;
                AbsoluteLayout.SetLayoutFlags(blocker, AbsoluteLayoutFlags.All);
                AbsoluteLayout.SetLayoutBounds(blocker, new(0, 0, 1, 1));
                plane.Children.Add(blocker);
            }
            entry.Frame.ZIndex = (_entries.Count - 1) * 2 + 1;
            entry.Frame.Loaded += OnFrameLoaded;
            entry.Frame.SizeChanged += OnGeometryChanged;
            entry.Frame.Children.Add(content);
            content.MeasureInvalidated += OnGeometryChanged;
            SetActiveEntry();
            plane.Children.Add(entry.Frame);
            _changing = false;
            _anchorPathsChanged = true;
            RefreshPlacement();
            if (!session.Completion.IsCompleted) _setAppearance(entry.Frame, true);
            return session;
        }
        catch
        {
            int index = _entries.IndexOf(entry);
            if (index >= 0) CloseFrom(index, UiOverlayCloseReason.Programmatic, restoreFocus: true);
            throw;
        }
        finally { _changing = false; }
    }

    /// <summary>Shows a single-selection menu anchored to a control or list item.</summary>
    public UiOverlaySession ShowMenu(VisualElement anchor, IReadOnlyList<UiOverlayAction> actions)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentOutOfRangeException.ThrowIfZero(actions.Count);
        var items = new VerticalStackLayout { Spacing = 4 };
        UiOverlaySession? session = null;
        foreach (var action in actions)
        {
            ArgumentNullException.ThrowIfNull(action);
            ArgumentException.ThrowIfNullOrWhiteSpace(action.Text);
            ArgumentNullException.ThrowIfNull(action.Invoke);
            var button = Ui.Button(action.Text);
            button.LineBreakMode = LineBreakMode.WordWrap;
            button.Clicked += (_, _) =>
            {
                if (session?.Close(UiOverlayCloseReason.Action) == true) action.Invoke();
            };
            items.Children.Add(button);
        }
        var menu = Ui.Card(new ScrollView { Content = items }, padding: 6);
        session = Show(menu, new() { Anchor = anchor, DismissOnOutsideTap = true, InitialFocus = (Button)items.Children[0] });
        return session;
    }

    internal bool Close(UiOverlaySession session, UiOverlayCloseReason reason)
    {
        VerifyAccess();
        int index = _entries.FindIndex(entry => ReferenceEquals(entry.Session, session));
        if (index < 0) return false;
        CloseFrom(index, reason, restoreFocus: true);
        return true;
    }

    internal void SuspendPlacement(bool suspended)
    {
        _placementSuspended = suspended;
        if (!suspended) QueuePlacement();
    }

    internal void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _root.SizeChanged -= OnGeometryChanged;
        _root.Unloaded -= OnUnloaded;
        _modalInput.Dispose();
        _overlayInput.Dispose();
        CloseFrom(0, UiOverlayCloseReason.WindowClosed, restoreFocus: false);
    }

    private Entry? Top => _entries.Count == 0 ? null : _entries[^1];

    private ValueTask<UiInputOutcome> Route(UiInputRequest input, bool modal)
    {
        if (Top is not { } top || (top.Plane == ModalLayer) != modal ||
            !modal && !OverlayLayer.IsEnabled) return ValueTask.FromResult(default(UiInputOutcome));
        if (input.Action is not (UiInputAction.Back or UiInputAction.Cancel))
            return ValueTask.FromResult(modal ? new UiInputOutcome(UiInputStatus.Cancelled) : default);
        if (!top.Options.DismissOnBack || _changing) return ValueTask.FromResult(new UiInputOutcome(UiInputStatus.Cancelled));
        CloseFrom(_entries.Count - 1, UiOverlayCloseReason.Back, restoreFocus: true);
        return ValueTask.FromResult(new UiInputOutcome(UiInputStatus.Handled));
    }

    private void CloseFrom(int index, UiOverlayCloseReason reason, bool restoreFocus)
    {
        if (index >= _entries.Count) return;
        bool wasChanging = _changing;
        var focus = _entries[index].PreviousFocus;
        var closed = _entries.GetRange(index, _entries.Count - index);
        _entries.RemoveRange(index, closed.Count);
        try
        {
            _changing = true;
            for (int i = closed.Count - 1; i >= 0; i--)
            {
                var entry = closed[i];
                _setAppearance(entry.Frame, false);
                entry.Frame.Loaded -= OnFrameLoaded;
                entry.Frame.SizeChanged -= OnGeometryChanged;
                entry.Content.MeasureInvalidated -= OnGeometryChanged;
                entry.Plane.Children.Remove(entry.Frame);
                if (entry.Blocker is { } blocker)
                {
                    blocker.GestureRecognizers.Clear();
                    entry.Plane.Children.Remove(blocker);
                }
                entry.Frame.Children.Clear();
            }

            ObserveAnchorPaths();
            SetActiveEntry();
        }
        finally
        {
            _changing = wasChanging;
            for (int i = 0; i < closed.Count; i++)
                closed[i].Session.Complete(i == 0 || reason == UiOverlayCloseReason.WindowClosed ? reason : UiOverlayCloseReason.ParentClosed);
        }
        if (restoreFocus && !TryFocus(focus) && Top is { } active) FocusEntry(active);
    }

    private void SetActiveEntry()
    {
        var top = Top;
        foreach (var entry in _entries)
        {
            bool active = ReferenceEquals(entry, top);
            entry.Frame.IsEnabled = active;
            entry.Frame.InputTransparent = !active;
            if (entry.Blocker is { } blocker) blocker.InputTransparent = !active;
        }
        _setModal(top?.Plane == ModalLayer);
    }

    private void RefreshPlacement()
    {
        _placementQueued = false;
        if (_changing || _placementSuspended || _disposed || _entries.Count == 0) return;
        _changing = true;
        try
        {
            if (_anchorPathsChanged) ObserveAnchorPaths();
            var viewport = new Size(_root.Width, _root.Height);
            bool measured = viewport.Width > 0 && viewport.Height > 0;
            var limit = measured ? UiOverlayPlacement.Available(viewport) : default;
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                Rect? anchorBounds = null;
                if (entry.Options.Anchor is { } anchor)
                {
                    bool visible = BelongsTo(anchor, _root, requireVisible: true);
                    bool anchorMeasured = measured && anchor.Width > 0 && anchor.Height > 0;
                    if (visible && anchorMeasured) anchorBounds = UiOverlayPlacement.AnchorBounds(anchor, _root, viewport);
                    if (!visible || anchorMeasured && anchorBounds is null)
                    {
                        CloseFrom(i, UiOverlayCloseReason.AnchorUnavailable, restoreFocus: true);
                        break;
                    }
                    if (anchorBounds is null)
                    {
                        AbsoluteLayout.SetLayoutBounds(entry.Frame, Rect.Zero);
                        continue;
                    }
                }
                if (!measured) continue;
                var desired = ((IView)entry.Content).Measure(limit.Width, limit.Height);
                var bounds = UiOverlayPlacement.Place(viewport, desired, anchorBounds);
                if (AbsoluteLayout.GetLayoutBounds(entry.Frame) != bounds) AbsoluteLayout.SetLayoutBounds(entry.Frame, bounds);
            }
        }
        finally { _changing = false; }
        if (Top is { } top && top.Frame.IsLoaded && top.Frame.Width > 0 && !top.Focused) FocusEntry(top);
    }

    private void ObserveAnchorPaths()
    {
        _anchorPathsChanged = false;
        var needed = new HashSet<VisualElement>();
        foreach (var entry in _entries)
        {
            for (Element? element = entry.Options.Anchor; element is not null && !ReferenceEquals(element, _root); element = element.Parent)
                if (element is VisualElement view) needed.Add(view);
        }
        foreach (var element in _anchorPath)
        {
            if (needed.Contains(element)) continue;
            element.PropertyChanged -= OnAnchorChanged;
            element.ParentChanged -= OnAnchorParentChanged;
            if (element is ScrollView scroll) scroll.Scrolled -= OnScrolled;
        }
        foreach (var element in needed)
        {
            if (_anchorPath.Contains(element)) continue;
            element.PropertyChanged += OnAnchorChanged;
            element.ParentChanged += OnAnchorParentChanged;
            if (element is ScrollView scroll) scroll.Scrolled += OnScrolled;
        }
        _anchorPath.Clear();
        _anchorPath.UnionWith(needed);
    }

    private void VerifyAccess()
    {
        if (_owner.IsDispatchRequired || _changing)
            throw new InvalidOperationException("Update overlays on their window dispatcher outside a visual tree change.");
    }

    private void QueuePlacement()
    {
        if (_disposed || _changing || _placementSuspended || _placementQueued || _entries.Count == 0) return;
        _placementQueued = true;
        if (!_owner.TryDispatch(RefreshPlacement)) _placementQueued = false;
    }

    private void OnGeometryChanged(object? sender, EventArgs args) => QueuePlacement();
    private void OnScrolled(object? sender, ScrolledEventArgs args) => QueuePlacement();
    private void OnUnloaded(object? sender, EventArgs args) => CloseFrom(0, UiOverlayCloseReason.WindowClosed, restoreFocus: false);

    private void OnAnchorParentChanged(object? sender, EventArgs args)
    {
        _anchorPathsChanged = true;
        QueuePlacement();
    }

    private void OnAnchorChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(VisualElement.Width) or nameof(VisualElement.Height) or nameof(VisualElement.X) or
            nameof(VisualElement.Y) or nameof(VisualElement.TranslationX) or nameof(VisualElement.TranslationY) or
            nameof(VisualElement.IsVisible) || args.PropertyName == nameof(VisualElement.Opacity) && sender is VisualElement { Opacity: <= 0 })
            QueuePlacement();
    }

    private void OnFrameLoaded(object? sender, EventArgs args)
    {
        if (Top is { } entry && ReferenceEquals(entry.Frame, sender)) QueuePlacement();
    }

    private void FocusEntry(Entry entry)
    {
        entry.Focused = true;
        var target = entry.Options.InitialFocus ?? Find(entry.Content, static view =>
            view.IsEnabled && view.IsVisible && view is Button or InputView or Picker or CheckBox or RadioButton);
        if (!TryFocus(target)) entry.Focused = false;
    }

    private bool TryFocus(VisualElement? view) => view is { IsEnabled: true, Handler: not null } &&
        BelongsTo(view, _root, requireVisible: true) && view.Focus();

    private static VisualElement? Find(IVisualTreeElement root, Func<VisualElement, bool> predicate)
    {
        if (root is VisualElement view && predicate(view)) return view;
        foreach (var child in root.GetVisualChildren())
            if (Find(child, predicate) is { } match) return match;
        return null;
    }

    private static bool BelongsTo(VisualElement view, VisualElement root, bool requireVisible = false)
    {
        for (Element? element = view; element is not null; element = element.Parent)
        {
            if (requireVisible && element is VisualElement visual && (!visual.IsVisible || visual.Opacity <= 0)) return false;
            if (ReferenceEquals(element, root)) return true;
        }
        return false;
    }

    private static AbsoluteLayout CreateLayer() => new()
    {
        InputTransparent = true, CascadeInputTransparent = false, IsClippedToBounds = true,
        SafeAreaEdges = SafeAreaEdges.None,
    };

    private sealed class Entry(UiOverlaySession session, UiOverlayOptions options, AbsoluteLayout plane, View content, VisualElement? previousFocus)
    {
        internal UiOverlaySession Session { get; } = session;
        internal UiOverlayOptions Options { get; } = options;
        internal AbsoluteLayout Plane { get; } = plane;
        internal View Content { get; } = content;
        internal VisualElement? PreviousFocus { get; } = previousFocus;
        internal Grid Frame { get; } = new() { IsClippedToBounds = true };
        internal BoxView? Blocker { get; set; }
        internal bool Focused { get; set; }
    }
}
