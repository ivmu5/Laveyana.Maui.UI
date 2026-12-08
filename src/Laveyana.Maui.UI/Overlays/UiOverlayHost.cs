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
    private bool _changing, _placementSuspended, _placementQueued, _anchorPathsChanged, _disposed, _unloadPending, _faulted;
    private readonly List<Entry> _residual = [];
    private double _modalBackdropOpacity = .26;
    private ExitTransition? _exit;
    private Action? _exitFrameDemand;

    /// <summary>Whether the host needs visual-only exit frames. Does not imply an open overlay.</summary>
    public bool NeedsExitFrames => _exit is not null;

    /// <summary>Connects an existing window frame clock. The callback observes NeedsExitFrames.
    /// Pass null to detach and finish the exit immediately. No separate timer is created.</summary>
    public void ConfigureExitFrames(Action? onDemandChanged)
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        FinishExitCore();
        _exitFrameDemand = onDemandChanged;
    }

    /// <summary>Advances the exit using a monotonic timestamp in seconds on the window dispatcher.</summary>
    public void AdvanceExitFrame(double timestamp)
    {
        VerifyAccess();
        if (_exit is not { } exit) return;
        if (!double.IsFinite(timestamp))
        {
            FinishExitCore();
            return;
        }
        exit.Start ??= timestamp;
        double elapsed = timestamp - exit.Start.Value;
        if (elapsed < 0 || elapsed >= exit.Seconds)
        {
            FinishExitCore();
            return;
        }
        try { exit.Surface.Opacity = 1 - elapsed / exit.Seconds; }
        catch (Exception failure)
        {
            Record("overlay.exit", failure);
            FinishExitCore();
        }
    }

    /// <summary>Finishes decorative exit visuals, for example when rendering is suspended.</summary>
    public void FinishExit()
    {
        VerifyAccess();
        FinishExitCore();
    }

    /// <summary>Opacity of the single dimming scrim beneath the first hosted modal or exclusive gesture overlay.
    /// Set on the window dispatcher; updates an existing scrim without reopening its session.</summary>
    public double ModalBackdropOpacity
    {
        get => _modalBackdropOpacity;
        set
        {
            VerifyAccess();
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!double.IsFinite(value) || value < 0 || value > 1)
                throw new ArgumentOutOfRangeException(nameof(value), "Opacity must be finite and between zero and one.");
            if (_modalBackdropOpacity == value) return;
            // At most one entry owns a dimming scrim. Nested blockers remain
            // transparent, including when the configured opacity is zero.
            foreach (var entry in _entries)
                if (entry.DimsBackdrop && entry.Blocker is { } blocker)
                    blocker.Color = Colors.Black.WithAlpha((float)value);
            _modalBackdropOpacity = value;
        }
    }

    /// <summary>Gets the most recent overlay failure, including post-dismissal presentation errors.</summary>
    public UiError? LastError { get; private set; }

    /// <summary>Gets the number of logically open overlays on the owning dispatcher.</summary>
    public int OpenCount => _entries.Count;

    /// <summary>Gets whether visual cleanup or activation failed and the host requires recreation.</summary>
    public bool IsFaulted => _faulted;

    internal UiOverlayHost(Grid root, IUiDispatcher owner, UiInputRouter router, Action<bool> setModal,
        Func<VisualElement, bool> inWorkspaceModal, Action<VisualElement, bool> setAppearance)
    {
        (_root, _owner, Router, _setModal, _inWorkspaceModal, _setAppearance) =
            (root, owner, router, setModal, inWorkspaceModal, setAppearance);
        _modalInput = router.Register(UiInputLayer.Modal, (input, token) => Route(input, modal: true, token));
        _overlayInput = router.Register(UiInputLayer.Overlay, (input, token) => Route(input, modal: false, token));
        _root.SizeChanged += OnGeometryChanged;
        _root.Unloaded += OnUnloaded;
        OverlayLayer.PropertyChanged += OnOverlayLayerChanged;
    }

    internal UiInputRouter Router { get; }
    internal AbsoluteLayout OverlayLayer { get; } = CreateLayer();
    internal AbsoluteLayout ModalLayer { get; } = CreateLayer();

    /// <summary>Shows an unattached view as a popover or modal panel on the window UI thread.</summary>
    public UiOverlaySession Show(View content, UiOverlayOptions? options = null)
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_faulted) throw new InvalidOperationException("The overlay host could not restore its visual state; recreate the window.");
        ArgumentNullException.ThrowIfNull(content);
        options ??= new();
        if (content.Parent is not null) throw new ArgumentException("Overlay content already has a parent.", nameof(content));
        if (!double.IsFinite(options.ExitFadeSeconds) || options.ExitFadeSeconds < 0 || options.ExitFadeSeconds > 1)
            throw new ArgumentException("Exit fade must be finite and between zero and one second.", nameof(options));
        if (!Enum.IsDefined(options.Placement) || !double.IsFinite(options.BottomSheetBreakpoint) ||
            options.BottomSheetBreakpoint <= 0 || !double.IsFinite(options.BottomSheetTopInset) ||
            options.BottomSheetTopInset < 0)
            throw new ArgumentException("Invalid overlay placement settings.", nameof(options));
        if (options.DismissWhileNavigationPending &&
            (!options.IsModal || !options.DismissOnBack || options.BackNavigationScope is not null ||
                options.PointerCaptureOwner is not null))
            throw new ArgumentException("Pending navigation dismissal requires an ordinary dismissible modal.", nameof(options));
        if (options.BackNavigationScope is { } backScope &&
            (!options.IsModal || !options.DismissOnBack || options.DismissOnOutsideTap ||
                !Router.OwnsManagedScope(backScope)))
            throw new ArgumentException("A navigation-owned Back requires a modal and a scope of this window.", nameof(options));
        if (Top?.Options.PointerCaptureOwner is not null)
            throw new InvalidOperationException("Close the captured-pointer overlay before opening another overlay.");
        if (options.PointerCaptureOwner is { } capture &&
            (_entries.Count != 0 || !OverlayLayer.IsEnabled || _inWorkspaceModal(capture) ||
                options.IsModal || options.Anchor is not null || options.AnchorPoint is not null ||
                options.Placement != UiOverlayPlacementMode.Default || options.InitialFocus is not null ||
                options.BackNavigationScope is not null || !options.DismissOnBack ||
                !IsCaptureOwnerAvailable(capture)))
            throw new ArgumentException("Captured-pointer overlays require an exclusive, enabled workspace owner and default non-modal placement.", nameof(options));
        if (options.AnchorPoint is { } point &&
            (options.Anchor is not null || !double.IsFinite(point.X) || !double.IsFinite(point.Y)))
            throw new ArgumentException("Use one anchor and supply a finite workspace-root point.", nameof(options));
        if (options.Anchor is { } anchor && !BelongsTo(anchor, _root, requireVisible: true))
            throw new ArgumentException("The anchor must be visible in this workspace.", nameof(options));
        if (options.InitialFocus is { } initial && !BelongsTo(initial, content))
            throw new ArgumentException("The focus target must belong to the overlay content.", nameof(options));

        bool captured = options.PointerCaptureOwner is not null;
        var previousFocus = captured ? null : Find(_root, static view => view.IsFocused) ?? options.Anchor;
        bool modalOpen = _entries.Count > 0 && _entries[^1].Plane == ModalLayer;
        var plane = modalOpen || options.IsModal || options.Anchor is { } anchored && _inWorkspaceModal(anchored)
            ? ModalLayer : OverlayLayer;
        var session = new UiOverlaySession(this);
        var entry = new Entry(session, options, plane, content, previousFocus);
        _changing = true;
        try
        {
            // A new overlay must never share the viewport with a retired visual.
            FinishExitCore();
            _entries.Add(entry);
            if (options.PointerCaptureOwner is { } captureOwner)
                captureOwner.Unloaded += OnCaptureOwnerUnloaded;
            if (options.IsModal || options.DismissOnOutsideTap || captured)
            {
                entry.DimsBackdrop = captured || options.IsModal && !modalOpen;
                var blocker = new BoxView
                {
                    Color = entry.DimsBackdrop ? Colors.Black.WithAlpha((float)_modalBackdropOpacity) : Colors.Transparent
                };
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
            EndChange(false);
            _anchorPathsChanged = true;
            RefreshPlacement();
            if (!session.Completion.IsCompleted)
            {
                _setAppearance(entry.Frame, true);
                if (options.DismissWhileNavigationPending && !session.Completion.IsCompleted)
                    Router.RegisterGuardDismissal(() => DismissPendingGuard(entry));
            }
            return session;
        }
        catch (Exception failure)
        {
            Record("overlay.show", failure);
            int index = _entries.IndexOf(entry);
            var cleanup = index >= 0 ? CloseFrom(index, UiOverlayCloseReason.Faulted, restoreFocus: true) : null;
            if (cleanup is not null) throw new AggregateException(failure, cleanup).Flatten();
            throw;
        }
        finally { EndChange(false); }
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
                if (session is not { } current || !current.Close(UiOverlayCloseReason.Action) || current.CloseError is not null) return;
                try { action.Invoke(); }
                catch (Exception failure) { Record("overlay.action", failure); }
            };
            items.Children.Add(button);
        }
        var menu = Ui.Card(new MenuScrollView { Content = items }, padding: 6);
        // ScrollView may request the entire available width. Bound menu cards,
        // not arbitrary popovers or bottom sheets.
        menu.MaximumWidthRequest = 320;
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
        if (suspended) FinishExitCore();
        else QueuePlacement();
    }

    internal void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _unloadPending = false;
        FinishExitCore();
        _exitFrameDemand = null;
        var failures = new List<Exception>();
        Attempt(failures, () => _root.SizeChanged -= OnGeometryChanged);
        Attempt(failures, () => _root.Unloaded -= OnUnloaded);
        Attempt(failures, () => OverlayLayer.PropertyChanged -= OnOverlayLayerChanged);
        Attempt(failures, _modalInput.Dispose);
        Attempt(failures, _overlayInput.Dispose);
        // Retry only entries left physically attached by an earlier failed close.
        var residual = _residual.ToArray();
        _residual.Clear();
        foreach (var entry in residual) DetachEntry(entry, failures);
        if (CloseFrom(0, UiOverlayCloseReason.WindowClosed, restoreFocus: false) is { } close)
            failures.Add(close);
        Attempt(failures, ObserveAnchorPaths);
        Attempt(failures, () => _setModal(false));
        _residual.Clear();
        _placementQueued = false;
        if (failures.Count != 0)
        {
            var failure = new AggregateException("Overlay shutdown failed.", failures).Flatten();
            Record("overlay.shutdown", failure);
            throw failure;
        }
    }

    private Entry? Top => _entries.Count == 0 ? null : _entries[^1];

    private ValueTask<UiInputOutcome> Route(UiInputRequest input, bool modal, CancellationToken token)
    {
        if (_disposed) return ValueTask.FromResult(default(UiInputOutcome));
        if (_changing) return ValueTask.FromResult(new UiInputOutcome(UiInputStatus.Cancelled));
        if (_faulted) return ValueTask.FromResult(new UiInputOutcome(UiInputStatus.Failed,
            LastError ?? new("overlay.faulted", "The overlay host requires recreation.")));
        if (Top is not { } top ||
            (top.Plane == ModalLayer || top.Options.PointerCaptureOwner is not null) != modal ||
            top.Plane == OverlayLayer && !OverlayLayer.IsEnabled) return ValueTask.FromResult(default(UiInputOutcome));
        if (input.Action is not (UiInputAction.Back or UiInputAction.Cancel))
            return ValueTask.FromResult(modal ? new UiInputOutcome(UiInputStatus.Cancelled) : default);
        if (!top.Options.DismissOnBack) return ValueTask.FromResult(new UiInputOutcome(UiInputStatus.Cancelled));
        if (top.Options.BackNavigationScope is { } scope)
            return Router.RouteOverlayBackAsync(scope, token);
        var failure = CloseFrom(_entries.Count - 1, UiOverlayCloseReason.Back, restoreFocus: true);
        return ValueTask.FromResult(failure is null ? new UiInputOutcome(UiInputStatus.Handled)
            : new UiInputOutcome(UiInputStatus.Failed, LastError));
    }

    private UiInputOutcome DismissPendingGuard(Entry expected)
    {
        // This narrow callback deliberately does not route any other target,
        // restore a different modal or call the navigation service again.
        if (_disposed || _faulted || _changing || !ReferenceEquals(Top, expected) ||
            expected.Session.Completion.IsCompleted) return new(UiInputStatus.Cancelled);
        var failure = CloseFrom(_entries.Count - 1, UiOverlayCloseReason.Back, restoreFocus: true);
        return failure is null ? new(UiInputStatus.Handled) : new(UiInputStatus.Failed, LastError);
    }

    private Exception? CloseFrom(int index, UiOverlayCloseReason reason, bool restoreFocus)
    {
        if (index >= _entries.Count) return null;
        bool wasChanging = _changing;
        var focus = _entries[index].PreviousFocus;
        var closed = _entries.GetRange(index, _entries.Count - index);
        var exitEntry = index == 0 && closed.Count == 1 && !_disposed && !_placementSuspended &&
            _exitFrameDemand is not null && closed[0].Options.ExitFadeSeconds > 0 &&
            closed[0].Options.PointerCaptureOwner is null && closed[0].Options.BackNavigationScope is null &&
            reason is (UiOverlayCloseReason.Programmatic or UiOverlayCloseReason.Action or
                UiOverlayCloseReason.Back or UiOverlayCloseReason.OutsideTap)
            ? closed[0] : null;
        var exitBounds = exitEntry is null ? Rect.Zero : AbsoluteLayout.GetLayoutBounds(exitEntry.Frame);
        var exitColor = exitEntry?.DimsBackdrop == true ? exitEntry.Blocker?.Color : null;
        var failures = new List<Exception>();
        _changing = true;
        _entries.RemoveRange(index, closed.Count);
        try
        {
            for (int i = closed.Count - 1; i >= 0; i--)
            {
                var entry = closed[i];
                DetachEntry(entry, failures);
                if (entry.Frame.Parent is not null || entry.Content.Parent is not null ||
                    entry.Blocker?.Parent is not null)
                {
                    _faulted = true;
                    failures.Add(new InvalidOperationException("A dismissed overlay still has attached visual elements."));
                    _residual.Add(entry);
                }
            }

            Attempt(failures, ObserveAnchorPaths);
            if (Top is { } top) top.Focused = false;
            int beforeActivation = failures.Count;
            ApplyActiveEntry(failures);
            if (failures.Count != beforeActivation) _faulted = true;
            if (restoreFocus && !_disposed && !_faulted)
                Attempt(failures, () =>
                {
                    // Never restore focus behind a remaining modal or popover.
                    if (Top is { } active)
                    {
                        if (focus is not null && BelongsTo(focus, active.Content) && TryFocus(focus))
                            active.Focused = true;
                        else FocusEntry(active);
                    }
                    else TryFocus(focus);
                });
        }
        finally
        {
            // This visual is independent of the closed entry and its result.
            // Failure to animate must never fault an otherwise successful close.
            if (failures.Count == 0 && exitEntry is not null && !_unloadPending && !_faulted)
                TryStartExit(exitEntry, exitBounds, exitColor);
            UiError? error = failures.Count == 0 ? null : Record("overlay.close",
                new AggregateException("One or more overlay close steps failed.", failures).Flatten());
            // Complete every session once even if native detachment failed.
            for (int i = 0; i < closed.Count; i++)
                closed[i].Session.Complete(i == 0 || reason == UiOverlayCloseReason.WindowClosed
                    ? reason : UiOverlayCloseReason.ParentClosed, error);
            EndChange(wasChanging);
        }
        return failures.Count == 0 ? null : new AggregateException(failures).Flatten();
    }

    private void TryStartExit(Entry entry, Rect bounds, Color? color)
    {
        if (_exitFrameDemand is null || !OverlayLayer.IsEnabled || _disposed ||
            _placementSuspended || _unloadPending) return;
        AbsoluteLayout? surface = null;
        try
        {
            bool validBounds = double.IsFinite(bounds.X) && double.IsFinite(bounds.Y) &&
                double.IsFinite(bounds.Width) && double.IsFinite(bounds.Height) &&
                bounds.Width > 0 && bounds.Height > 0;
            View? visual = validBounds ? entry.Options.ExitVisualFactory?.Invoke() : null;
            if (visual is not null && (ReferenceEquals(visual, entry.Content) || visual.Parent is not null))
                throw new InvalidOperationException("Exit visuals must be independent unattached decorative views.");
            if (visual is null && (color is null || color.Alpha <= 0)) return;

            surface = new AbsoluteLayout
            {
                InputTransparent = true, CascadeInputTransparent = true,
                IsEnabled = false, IsClippedToBounds = true
            };
            if (color is { Alpha: > 0 })
            {
                var scrim = new BoxView { Color = color, InputTransparent = true };
                AbsoluteLayout.SetLayoutFlags(scrim, AbsoluteLayoutFlags.All);
                AbsoluteLayout.SetLayoutBounds(scrim, new(0, 0, 1, 1));
                surface.Children.Add(scrim);
            }
            if (visual is not null)
            {
                visual.InputTransparent = true;
                visual.IsEnabled = false;
                AbsoluteLayout.SetLayoutBounds(visual, bounds);
                surface.Children.Add(visual);
            }
            AbsoluteLayout.SetLayoutFlags(surface, AbsoluteLayoutFlags.All);
            AbsoluteLayout.SetLayoutBounds(surface, new(0, 0, 1, 1));
            _exit = new(surface, entry.Options.ExitFadeSeconds);
            OverlayLayer.Children.Add(surface);
            NotifyExitFrameDemand();
        }
        catch (Exception failure)
        {
            Record("overlay.exit", failure);
            if (_exit is not null) FinishExitCore();
            else if (surface is not null) RemoveExitSurface(surface);
        }
    }

    private void FinishExitCore()
    {
        if (_exit is not { } exit) return;
        _exit = null;
        RemoveExitSurface(exit.Surface);
        try { NotifyExitFrameDemand(); }
        catch (Exception failure) { Record("overlay.exit.clock", failure); }
    }

    private void RemoveExitSurface(AbsoluteLayout surface)
    {
        // Even a failed native removal must not leave a visible or interactive
        // retired card. The layer itself is removed at workspace shutdown.
        var failures = new List<Exception>();
        Attempt(failures, () => surface.IsVisible = false);
        Attempt(failures, () => surface.Children.Clear());
        Attempt(failures, () => OverlayLayer.Children.Remove(surface));
        if (failures.Count != 0)
            Record("overlay.exit.cleanup", new AggregateException(failures).Flatten());
    }

    private void NotifyExitFrameDemand() => _exitFrameDemand?.Invoke();

    private sealed class ExitTransition(AbsoluteLayout surface, double seconds)
    {
        internal AbsoluteLayout Surface { get; } = surface;
        internal double Seconds { get; } = seconds;
        internal double? Start;
    }

    private void DetachEntry(Entry entry, List<Exception> failures)
    {
        if (entry.Options.PointerCaptureOwner is { } captureOwner)
            Attempt(failures, () => captureOwner.Unloaded -= OnCaptureOwnerUnloaded);
        // Disable interaction first; a failed native removal must not leave a clickable ghost.
        Attempt(failures, () => entry.Frame.InputTransparent = true);
        Attempt(failures, () => entry.Frame.IsEnabled = false);
        Attempt(failures, () => _setAppearance(entry.Frame, false));
        Attempt(failures, () => entry.Frame.Loaded -= OnFrameLoaded);
        Attempt(failures, () => entry.Frame.SizeChanged -= OnGeometryChanged);
        Attempt(failures, () => entry.Content.MeasureInvalidated -= OnGeometryChanged);
        if (entry.Blocker is { } blocker)
        {
            Attempt(failures, () => blocker.InputTransparent = true);
            Attempt(failures, () => blocker.IsEnabled = false);
            Attempt(failures, () => blocker.GestureRecognizers.Clear());
            Attempt(failures, () =>
            {
                if (entry.Plane.Children.Contains(blocker)) entry.Plane.Children.Remove(blocker);
            });
        }
        Attempt(failures, () =>
        {
            if (entry.Plane.Children.Contains(entry.Frame)) entry.Plane.Children.Remove(entry.Frame);
        });
        Attempt(failures, () =>
        {
            if (entry.Frame.Children.Contains(entry.Content)) entry.Frame.Children.Remove(entry.Content);
        });
    }

    private void SetActiveEntry()
    {
        var failures = new List<Exception>();
        ApplyActiveEntry(failures);
        if (failures.Count != 0) throw new AggregateException(failures).Flatten();
    }

    private void ApplyActiveEntry(List<Exception> failures)
    {
        var top = Top;
        foreach (var entry in _entries)
        {
            bool active = ReferenceEquals(entry, top);
            Attempt(failures, () => entry.Frame.IsEnabled = active);
            // The held-pointer surface is visual-only. New gestures hit its
            // full-window blocker, while the existing native capture remains
            // on the initiating control.
            Attempt(failures, () => entry.Frame.InputTransparent = !active || entry.Options.PointerCaptureOwner is not null);
            if (entry.Blocker is { } blocker) Attempt(failures, () => blocker.InputTransparent = !active);
        }
        Attempt(failures, () => _setModal(top?.Plane == ModalLayer));
    }

    private static void Attempt(List<Exception> failures, Action action)
    {
        try { action(); }
        catch (Exception failure) { failures.Add(failure); }
    }

    private UiError Record(string code, Exception failure) =>
        LastError = new(code, string.IsNullOrWhiteSpace(failure.Message) ? "Overlay operation failed." : failure.Message);

    private void EndChange(bool previous)
    {
        _changing = previous;
        if (!_changing && _unloadPending)
        {
            _unloadPending = false;
            FinishExitCore();
            CloseFrom(0, UiOverlayCloseReason.WindowClosed, restoreFocus: false);
        }
        else if (!_changing && Top is { Options.PointerCaptureOwner: not null, CaptureOwnerLost: true })
            CloseFrom(_entries.Count - 1, UiOverlayCloseReason.AnchorUnavailable, restoreFocus: false);
    }

    private void RefreshPlacement()
    {
        _placementQueued = false;
        if (_changing || _placementSuspended || _disposed || _faulted || _entries.Count == 0) return;
        _changing = true;
        int current = 0;
        try
        {
            if (_anchorPathsChanged) ObserveAnchorPaths();
            var viewport = new Size(_root.Width, _root.Height);
            bool measured = double.IsFinite(viewport.Width) && double.IsFinite(viewport.Height) &&
                viewport.Width > 0 && viewport.Height > 0;
            var limit = measured ? UiOverlayPlacement.Available(viewport) : default;
            for (int i = 0; i < _entries.Count; i++)
            {
                current = i;
                var entry = _entries[i];
                if (entry.Options.PointerCaptureOwner is { } captureOwner)
                {
                    if (entry.CaptureOwnerLost || !OverlayLayer.IsEnabled || !IsCaptureOwnerAvailable(captureOwner))
                    {
                        CloseFrom(i, UiOverlayCloseReason.AnchorUnavailable, restoreFocus: false);
                        break;
                    }
                    if (measured)
                    {
                        var full = new Rect(0, 0, viewport.Width, viewport.Height);
                        if (AbsoluteLayout.GetLayoutBounds(entry.Frame) != full)
                            AbsoluteLayout.SetLayoutBounds(entry.Frame, full);
                    }
                    continue;
                }
                bool sheet = measured && UiOverlayPlacement.UseBottomSheet(viewport, entry.Options);
                Rect? anchorBounds = null;
                if (entry.Options.Anchor is { } anchor)
                {
                    bool visible = BelongsTo(anchor, _root, requireVisible: true);
                    bool anchorMeasured = measured && anchor.Width > 0 && anchor.Height > 0;
                    if (visible && anchorMeasured && !sheet) anchorBounds = UiOverlayPlacement.AnchorBounds(anchor, _root, viewport);
                    if (!visible || !sheet && anchorMeasured && anchorBounds is null)
                    {
                        CloseFrom(i, UiOverlayCloseReason.AnchorUnavailable, restoreFocus: true);
                        break;
                    }
                    if (!sheet && anchorBounds is null)
                    {
                        AbsoluteLayout.SetLayoutBounds(entry.Frame, Rect.Zero);
                        continue;
                    }
                }
                if (!measured) continue;
                var measureLimit = sheet
                    ? UiOverlayPlacement.BottomSheetAvailable(viewport, entry.Options.BottomSheetTopInset) : limit;
                // The scrolling menu must size to its natural button content, not
                // the ScrollView's viewport-filling desired width.
                double? menuWidth = null;
                if (entry.Content is Border { Content: MenuScrollView { Content: VerticalStackLayout items } } menu)
                {
                    double natural = 0;
                    foreach (var child in items.Children)
                        natural = Math.Max(natural, child.Measure(double.PositiveInfinity, double.PositiveInfinity).Width);
                    menuWidth = UiOverlayPlacement.MenuWidth(measureLimit.Width, natural,
                        menu.Padding.HorizontalThickness + 2 * menu.StrokeThickness, menu.MaximumWidthRequest);
                    measureLimit = new Size(menuWidth.Value, measureLimit.Height);
                }
                var desired = ((IView)entry.Content).Measure(measureLimit.Width, measureLimit.Height);
                if (menuWidth is { } width) desired = new Size(width, desired.Height);
                var bounds = sheet
                    ? UiOverlayPlacement.PlaceBottomSheet(viewport, desired, entry.Options.BottomSheetTopInset)
                    : entry.Options.AnchorPoint is { } point
                        ? UiOverlayPlacement.PlaceAtPoint(viewport, desired, point)
                        : UiOverlayPlacement.Place(viewport, desired, anchorBounds);
                if (AbsoluteLayout.GetLayoutBounds(entry.Frame) != bounds) AbsoluteLayout.SetLayoutBounds(entry.Frame, bounds);
            }
        }
        catch (Exception failure)
        {
            Record("overlay.placement", failure);
            // A faulty measure/layout callback should not escape the native dispatcher
            // or be retried on every geometry event.
            CloseFrom(current, UiOverlayCloseReason.Faulted, restoreFocus: true);
        }
        finally { EndChange(false); }
        if (!_disposed && !_faulted && Top is { } top && top.Frame.IsLoaded && top.Frame.Width > 0 && !top.Focused)
        {
            _changing = true;
            try { FocusEntry(top); }
            catch (Exception failure) { top.Focused = true; Record("overlay.focus", failure); }
            finally { EndChange(false); }
        }
    }

    private void ObserveAnchorPaths()
    {
        _anchorPathsChanged = false;
        var needed = new HashSet<VisualElement>();
        foreach (var entry in _entries)
        {
            for (Element? element = entry.Options.Anchor ?? entry.Options.PointerCaptureOwner;
                element is not null && !ReferenceEquals(element, _root); element = element.Parent)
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
        if (_disposed || _faulted || _changing || _placementSuspended || _placementQueued || _entries.Count == 0) return;
        _placementQueued = true;
        try
        {
            if (!_owner.TryDispatch(RefreshPlacement))
            {
                _placementQueued = false;
                Record("overlay.dispatch", new InvalidOperationException("The dispatcher rejected overlay placement."));
            }
        }
        catch (Exception failure)
        {
            _placementQueued = false;
            Record("overlay.dispatch", failure);
        }
    }

    private void OnGeometryChanged(object? sender, EventArgs args)
    {
        if (ReferenceEquals(sender, _root)) FinishExitCore();
        QueuePlacement();
    }
    private void OnScrolled(object? sender, ScrolledEventArgs args) => QueuePlacement();
    private void OnUnloaded(object? sender, EventArgs args)
    {
        if (_changing) { _unloadPending = true; return; }
        FinishExitCore();
        CloseFrom(0, UiOverlayCloseReason.WindowClosed, restoreFocus: false);
    }

    private void OnOverlayLayerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(VisualElement.IsEnabled) || OverlayLayer.IsEnabled) return;
        FinishExitCore();
        if (Top?.Options.PointerCaptureOwner is not null) QueuePlacement();
    }

    private void OnCaptureOwnerUnloaded(object? sender, EventArgs args)
    {
        if (Top is not { } entry || !ReferenceEquals(entry.Options.PointerCaptureOwner, sender)) return;
        entry.CaptureOwnerLost = true;
        QueuePlacement();
    }

    private bool IsCaptureOwnerAvailable(VisualElement owner)
    {
        if (ReferenceEquals(owner, _root) || owner.InputTransparent ||
            !BelongsTo(owner, _root, requireVisible: true)) return false;
        for (Element? element = owner; element is not null; element = element.Parent)
        {
            if (element is VisualElement { IsEnabled: false }) return false;
            if (ReferenceEquals(element, _root)) return true;
        }
        return false;
    }

    private void OnAnchorParentChanged(object? sender, EventArgs args)
    {
        _anchorPathsChanged = true;
        QueuePlacement();
    }

    private void OnAnchorChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(VisualElement.Width) or nameof(VisualElement.Height) or nameof(VisualElement.X) or
            nameof(VisualElement.Y) or nameof(VisualElement.TranslationX) or nameof(VisualElement.TranslationY) or
            nameof(VisualElement.IsVisible) or nameof(VisualElement.IsEnabled) or nameof(VisualElement.InputTransparent) ||
            args.PropertyName == nameof(VisualElement.Opacity) && sender is VisualElement { Opacity: <= 0 })
            QueuePlacement();
    }

    private void OnFrameLoaded(object? sender, EventArgs args)
    {
        if (Top is { } entry && ReferenceEquals(entry.Frame, sender)) QueuePlacement();
    }

    private void FocusEntry(Entry entry)
    {
        entry.Focused = true;
        if (entry.Options.PointerCaptureOwner is not null) return;
        var target = entry.Options.InitialFocus ?? Find(entry.Content, static view =>
            view.IsEnabled && view.IsVisible && view is Button or InputView or Picker or CheckBox or RadioButton);
        if (!TryFocus(target)) entry.Focused = false;
    }

    private bool TryFocus(VisualElement? view)
    {
        if (view is not { Handler: not null } || !BelongsTo(view, _root, requireVisible: true)) return false;
        for (Element? element = view; element is not null; element = element.Parent)
            if (element is VisualElement { IsEnabled: false }) return false;
        return view.Focus();
    }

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

    private sealed class MenuScrollView : ScrollView { }

    private sealed class Entry(UiOverlaySession session, UiOverlayOptions options, AbsoluteLayout plane, View content, VisualElement? previousFocus)
    {
        internal UiOverlaySession Session { get; } = session;
        internal UiOverlayOptions Options { get; } = options;
        internal AbsoluteLayout Plane { get; } = plane;
        internal View Content { get; } = content;
        internal VisualElement? PreviousFocus { get; } = previousFocus;
        internal Grid Frame { get; } = new() { IsClippedToBounds = true };
        internal BoxView? Blocker { get; set; }
        internal bool DimsBackdrop { get; set; }
        internal bool CaptureOwnerLost { get; set; }
        internal bool Focused { get; set; }
    }
}
