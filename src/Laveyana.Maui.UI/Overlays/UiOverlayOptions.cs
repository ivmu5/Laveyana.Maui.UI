using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Navigation;
using Microsoft.Maui.Graphics;

namespace Laveyana.Maui.UI.Overlays;

/// <summary>Controls the geometry of an overlay within its workspace viewport.</summary>
public enum UiOverlayPlacementMode
{
    /// <summary>Center or follow the supplied anchor.</summary>
    Default,
    /// <summary>Fill the viewport width and align the measured content to its bottom edge.</summary>
    BottomSheet,
    /// <summary>Use a bottom sheet in narrow portrait viewports and default placement otherwise.</summary>
    AdaptiveBottomSheet,
}

/// <summary>Controls placement, dismissal, and focus for a workspace overlay.</summary>
public sealed class UiOverlayOptions
{
    /// <summary>Places the overlay next to an element in the same window. The default centers it.</summary>
    public VisualElement? Anchor { get; init; }

    /// <summary>Places the overlay at a fixed point in workspace-root device-independent coordinates.
    /// Mutually exclusive with Anchor. The point is clamped to the current viewport after resizing.</summary>
    public Point? AnchorPoint { get; init; }

    /// <summary>Chooses default, bottom-sheet, or responsive bottom-sheet placement.</summary>
    public UiOverlayPlacementMode Placement { get; init; }

    /// <summary>Exclusive width threshold in DIPs for adaptive portrait sheets.</summary>
    public double BottomSheetBreakpoint { get; init; } = 836;

    /// <summary>Minimum space above a bottom sheet, in workspace DIPs.</summary>
    public double BottomSheetTopInset { get; init; } = 36;

    /// <summary>Blocks interaction with the workspace while the overlay is open.</summary>
    public bool IsModal { get; init; }

    /// <summary>Shows an exclusive, full-viewport gesture overlay without disabling or refocusing
    /// the element that owns an already-started native pointer capture. The caller owns capture,
    /// pointer routing and release/cancel. Not a keyboard/accessibility modal; cannot be combined
    /// with IsModal, anchors, alternate placement, initial focus or navigation-owned Back.</summary>
    public VisualElement? PointerCaptureOwner { get; init; }

    /// <summary>Allows Back and Escape to dismiss the overlay.</summary>
    public bool DismissOnBack { get; init; } = true;

    /// <summary>Allows active user Back/Cancel to dismiss this exact modal confirmation while
    /// its managed navigation CanLeave callback awaits the result. Requires an ordinary
    /// modal with DismissOnBack. Has no effect outside a managed departure guard.
    /// Does not run another navigation operation or grant permission to leave.</summary>
    public bool DismissWhileNavigationPending { get; init; }

    /// <summary>Routes Back/Cancel to this exact active managed navigation scope instead of directly closing the session.
    /// Requires a modal, DismissOnBack=true, and DismissOnOutsideTap=false. The presenter owns closing and rollback.
    /// A rejected or exhausted scope consumes the input without falling through to another page.</summary>
    public UiNavigationScope? BackNavigationScope { get; init; }

    /// <summary>Dismisses and consumes a tap outside the overlay.</summary>
    public bool DismissOnOutsideTap { get; init; }

    /// <summary>Focuses a specific element inside the overlay when it opens.</summary>
    public VisualElement? InitialFocus { get; init; }

    /// <summary>Optional visual-only exit duration in seconds (0 through 1; default 0).
    /// Requires a host exit-frame consumer. Only an ordinary, last, cleanly closed overlay
    /// can animate; navigation-owned and captured-pointer sessions close immediately.</summary>
    public double ExitFadeSeconds { get; init; }

    /// <summary>Optionally creates an independent, unattached decorative representation of
    /// the closed card. Called on the owner after successful detachment, before completion.
    /// Must not return the original content, interactive controls, or reuse its live state.
    /// No visual factory is needed to fade the modal scrim alone.</summary>
    public Func<View?>? ExitVisualFactory { get; init; }
}

/// <summary>An action displayed as a keyboard-accessible button in a context menu.</summary>
/// <param name="Text">The button label.</param>
/// <param name="Invoke">The UI-thread callback invoked after dismissing the menu.</param>
public sealed record UiOverlayAction(string Text, Action Invoke);

/// <summary>Describes how an overlay closed.</summary>
public enum UiOverlayCloseReason
{
    /// <summary>The application closed the overlay.</summary>
    Programmatic,
    /// <summary>The user selected a menu action.</summary>
    Action,
    /// <summary>Back or Escape dismissed the overlay.</summary>
    Back,
    /// <summary>A tap outside the overlay dismissed it.</summary>
    OutsideTap,
    /// <summary>The anchor left the visible workspace.</summary>
    AnchorUnavailable,
    /// <summary>An overlay beneath this one closed.</summary>
    ParentClosed,
    /// <summary>The window lost its visual tree or closed.</summary>
    WindowClosed,
    /// <summary>Opening or updating the overlay failed.</summary>
    Faulted,
}

/// <summary>Controls an open overlay and reports its eventual dismissal.</summary>
public sealed class UiOverlaySession
{
    private readonly TaskCompletionSource<UiOverlayCloseReason> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private UiOverlayHost? _host;

    internal UiOverlaySession(UiOverlayHost host) => _host = host;

    /// <summary>Completes after logical dismissal and all cleanup attempts. Check CloseError for cleanup failure.</summary>
    public Task<UiOverlayCloseReason> Completion => _completion.Task;

    /// <summary>Gets a close diagnostic, if any cleanup step failed. Read after Completion.</summary>
    public UiError? CloseError { get; private set; }

    /// <summary>Closes this overlay and any overlays opened above it on the owning UI thread.</summary>
    public bool Close() => Close(UiOverlayCloseReason.Programmatic);

    internal bool Close(UiOverlayCloseReason reason) => _host?.Close(this, reason) ?? false;

    internal void Complete(UiOverlayCloseReason reason, UiError? error = null)
    {
        if (_host is null) return;
        CloseError = error;
        _host = null;
        _completion.TrySetResult(reason);
    }
}
