using Microsoft.Maui.Devices;

namespace Laveyana.Maui.UI.Windowing;

/// <summary>Identifies a named view slot in a workspace definition.</summary>
public abstract class UiWorkspaceSlot
{
    internal UiWorkspaceSlot(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>Gets the unique name of the slot in its definition.</summary>
    public string Name { get; }
}

/// <summary>Identifies a workspace slot and its view type.</summary>
public sealed class UiWorkspaceSlot<TView>(string name) : UiWorkspaceSlot(name) where TView : View;

/// <summary>Provides the standard workspace and five-zone slots.</summary>
public static class UiWorkspaceSlots
{
    /// <summary>Gets the leading exit for regular notifications.</summary>
    public static UiWorkspaceSlot<View> NotificationExit { get; } = new(nameof(NotificationExit));

    /// <summary>Gets the navigation area.</summary>
    public static UiWorkspaceSlot<View> Navigation { get; } = new(nameof(Navigation));

    /// <summary>Gets the central content area.</summary>
    public static UiWorkspaceSlot<View> Content { get; } = new(nameof(Content));

    /// <summary>Gets the contextual action area.</summary>
    public static UiWorkspaceSlot<View> Actions { get; } = new(nameof(Actions));

    /// <summary>Gets the trailing rail for running and completed background operations.</summary>
    public static UiWorkspaceSlot<View> CompactOperations { get; } = new(nameof(CompactOperations));

    /// <summary>Gets the library-managed header above the workspace.</summary>
    public static UiWorkspaceSlot<View> Header { get; } = new(nameof(Header));
}

/// <summary>Determines visual stacking independently of a slot's lifetime.</summary>
public enum UiWorkspaceLayer
{
    /// <summary>Background of the workspace.</summary>
    Background,

    /// <summary>Visuals under content, such as a spectrum.</summary>
    Underlay,

    /// <summary>Application content and its sections.</summary>
    Workspace,

    /// <summary>Nonmodal layer above the workspace.</summary>
    Overlay,

    /// <summary>Top layer which captures pointer input.</summary>
    Modal,
}

/// <summary>Determines how an existing view is presented.</summary>
public enum UiWorkspacePresentation
{
    /// <summary>Occupies a cell or span in its layer's grid.</summary>
    Grid,

    /// <summary>Occupies a cell in a parent grid slot.</summary>
    Inline,

    /// <summary>May overlap neighboring placements in its layer.</summary>
    Overlay,

    /// <summary>Detaches the view while retaining its window-owned instance.</summary>
    Collapsed,

    /// <summary>Reserves layout space while hiding the view and disabling its input.</summary>
    Hidden,
}

/// <summary>Gets the proportion of a client's available area.</summary>
public enum UiWorkspaceOrientation
{
    /// <summary>The available height is at least the available width.</summary>
    Portrait,

    /// <summary>The available width is greater than the available height.</summary>
    Landscape,
}

/// <summary>Describes the measured client area in device-independent units.</summary>
/// <param name="Width">The client width in DIP.</param>
/// <param name="Height">The client height in DIP.</param>
/// <param name="Platform">The running platform.</param>
/// <param name="Device">The device idiom.</param>
public readonly record struct UiWorkspaceViewport(double Width, double Height, DevicePlatform Platform, DeviceIdiom Device)
{
    /// <summary>Gets the orientation derived from the current client area.</summary>
    public UiWorkspaceOrientation Orientation => Width > Height ? UiWorkspaceOrientation.Landscape : UiWorkspaceOrientation.Portrait;
}

/// <summary>Configures a profile predicate for a measured client area.</summary>
public sealed class UiWorkspaceMatch
{
    /// <summary>Gets the inclusive minimum width.</summary>
    public double MinimumWidth { get; init; }

    /// <summary>Gets the exclusive upper width bound.</summary>
    public double MaximumWidth { get; init; } = double.PositiveInfinity;

    /// <summary>Gets the inclusive minimum height.</summary>
    public double MinimumHeight { get; init; }

    /// <summary>Gets the exclusive upper height bound.</summary>
    public double MaximumHeight { get; init; } = double.PositiveInfinity;

    /// <summary>Gets the required orientation when specified.</summary>
    public UiWorkspaceOrientation? Orientation { get; init; }

    /// <summary>Gets the required platform when specified.</summary>
    public DevicePlatform? Platform { get; init; }

    /// <summary>Gets the required device idiom when specified.</summary>
    public DeviceIdiom? Device { get; init; }

    internal bool Accepts(UiWorkspaceViewport viewport) =>
        viewport.Width >= MinimumWidth && viewport.Width < MaximumWidth &&
        viewport.Height >= MinimumHeight && viewport.Height < MaximumHeight &&
        (Orientation is null || Orientation == viewport.Orientation) &&
        (Platform is null || Platform == viewport.Platform) &&
        (Device is null || Device == viewport.Device);

    internal void Validate()
    {
        if (!double.IsFinite(MinimumWidth) || !double.IsFinite(MinimumHeight) || MinimumWidth < 0 || MinimumHeight < 0 ||
            !(MaximumWidth > MinimumWidth) || !(MaximumHeight > MinimumHeight) ||
            Orientation is { } orientation && !Enum.IsDefined(orientation))
            throw new ArgumentException("The profile match contains invalid bounds or orientation.");
    }
}

/// <summary>Configures the symmetric five-zone profile.</summary>
public sealed class UiFiveZoneWorkspaceOptions
{
    /// <summary>Gets the preferred center width, in DIP.</summary>
    public double ContentWidth { get; init; } = 720;

    /// <summary>Gets the minimum width of each navigation or action rail.</summary>
    public double MinimumRailWidth { get; init; } = 128;

    /// <summary>Gets the maximum width of each navigation or action rail.</summary>
    public double MaximumRailWidth { get; init; } = 192;

    /// <summary>Gets the reserved width of each auxiliary rail.</summary>
    public double AuxiliaryWidth { get; init; } = 88;

    /// <summary>Gets the gap between occupied zones.</summary>
    public double Gap { get; init; } = 8;

    /// <summary>Gets whether side rails may be used in a portrait client area.</summary>
    public bool AllowPortraitRails { get; init; }

    /// <summary>Gets whether both auxiliary presenters can appear as overlays when rails cannot fit.</summary>
    public bool OverlayAuxiliaryWhenCompact { get; init; } = true;
}

/// <summary>Describes one view placement in the workspace or a nested grid.</summary>
/// <param name="Slot">The registered view to place.</param>
/// <param name="Row">The zero-based row.</param>
/// <param name="Column">The zero-based column.</param>
/// <param name="RowSpan">The number of rows occupied.</param>
/// <param name="ColumnSpan">The number of columns occupied.</param>
/// <param name="Layer">The visual and input layer.</param>
/// <param name="Presentation">The presentation and visibility.</param>
/// <param name="Parent">An optional registered grid slot receiving the view.</param>
/// <param name="InputTransparent">Whether input should pass through the view.</param>
/// <param name="HorizontalAlignment">An optional alignment for the view's placement within its cell.</param>
public sealed record UiWorkspacePlacement(UiWorkspaceSlot Slot, int Row = 0, int Column = 0, int RowSpan = 1, int ColumnSpan = 1,
    UiWorkspaceLayer Layer = UiWorkspaceLayer.Workspace, UiWorkspacePresentation Presentation = UiWorkspacePresentation.Grid,
    UiWorkspaceSlot<Grid>? Parent = null, bool InputTransparent = false, LayoutOptions? HorizontalAlignment = null);

/// <summary>Controls how a page overrides a permanent workspace slot.</summary>
public enum UiWorkspaceVisibility
{
    /// <summary>Uses the presentation selected by the profile.</summary>
    Default,

    /// <summary>Hides the view and reserves its layout slot.</summary>
    Reserve,

    /// <summary>Detaches the view from the layout.</summary>
    Collapse,
}

/// <summary>Overrides the adaptive profile, library header visibility, or other permanent slots for a page.</summary>
public sealed class UiWorkspacePageOptions
{
    private readonly Dictionary<UiWorkspaceSlot, UiWorkspaceVisibility> _visibility = [];

    /// <summary>Gets the manually selected profile name, when specified.</summary>
    public string? Profile { get; init; }

    /// <summary>Gets the page-specific title, when specified.</summary>
    public string? Title { get; init; }

    /// <summary>Overrides the visibility of the given slot for this page.</summary>
    public UiWorkspacePageOptions SetVisibility(UiWorkspaceSlot slot, UiWorkspaceVisibility visibility)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (!Enum.IsDefined(visibility)) throw new ArgumentOutOfRangeException(nameof(visibility));
        _visibility[slot] = visibility;
        return this;
    }

    internal UiWorkspaceVisibility VisibilityOf(UiWorkspaceSlot slot) => _visibility.GetValueOrDefault(slot);
    internal IEnumerable<UiWorkspaceSlot> OverriddenSlots => _visibility.Keys;

    internal UiWorkspacePageOptions Copy()
    {
        var copy = new UiWorkspacePageOptions { Profile = Profile, Title = Title };
        foreach (var (slot, visibility) in _visibility) copy._visibility.Add(slot, visibility);
        return copy;
    }
}
