using Laveyana.Maui.UI.Layout;

namespace Laveyana.Maui.UI.Windowing;

/// <summary>Defines the geometry and typed view placements of one adaptive profile.</summary>
public sealed class UiWorkspaceProfileBuilder
{
    private WorkspaceGrid _root = WorkspaceGrid.Default;
    private readonly Dictionary<UiWorkspaceSlot<Grid>, WorkspaceGrid> _groups = [];
    private readonly List<UiWorkspacePlacement> _placements = [];

    /// <summary>Defines the rows and columns shared by the root layers.</summary>
    public UiWorkspaceProfileBuilder Grid(IEnumerable<GridLength> rows, IEnumerable<GridLength> columns, double spacing = 0)
    {
        _root = new(rows, columns, spacing);
        return this;
    }

    /// <summary>Defines rows and columns for a typed grid slot receiving inline content.</summary>
    public UiWorkspaceProfileBuilder Grid(UiWorkspaceSlot<Grid> slot, IEnumerable<GridLength> rows,
        IEnumerable<GridLength> columns, double spacing = 0)
    {
        ArgumentNullException.ThrowIfNull(slot);
        _groups.Add(slot, new(rows, columns, spacing));
        return this;
    }

    /// <summary>Places a registered view slot in the profile.</summary>
    public UiWorkspaceProfileBuilder Place(UiWorkspacePlacement placement)
    {
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(placement.Slot);
        _placements.Add(placement);
        return this;
    }

    internal WorkspacePlan Build(string profile) => new(profile, _root, new(_groups), _placements.ToArray());
}

/// <summary>Configures a reusable workspace definition in the application builder.</summary>
public sealed class UiWorkspaceBuilder
{
    private readonly Dictionary<UiWorkspaceSlot, Func<UiWorkspaceServices, View>> _factories = [];
    private readonly HashSet<UiWorkspaceSlot> _borrowed = [];
    private readonly List<WorkspaceProfile> _profiles = [];
    private WorkspaceProfile? _fallback;
    private (string Name, UiFiveZoneWorkspaceOptions Options)? _fiveZones;

    /// <summary>Registers a window-owned factory. Disposable views are released with the workspace.</summary>
    public UiWorkspaceBuilder View<TView>(UiWorkspaceSlot<TView> slot, Func<UiWorkspaceServices, TView> factory) where TView : View =>
        View(slot, factory, ownsView: true);

    /// <summary>Registers a factory with explicit disposal ownership. Set ownsView false for DI-owned or borrowed views.</summary>
    public UiWorkspaceBuilder View<TView>(UiWorkspaceSlot<TView> slot, Func<UiWorkspaceServices, TView> factory, bool ownsView) where TView : View
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(factory);
        if (_factories.Keys.Any(key => string.Equals(key.Name, slot.Name, StringComparison.Ordinal)))
            throw new ArgumentException($"A workspace slot named '{slot.Name}' is already registered.", nameof(slot));

        _factories.Add(slot, context => factory(context));
        if (!ownsView) _borrowed.Add(slot);
        return this;
    }

    /// <summary>Adds a profile in first-match order.</summary>
    public UiWorkspaceBuilder Profile(string name, UiWorkspaceMatch match, Action<UiWorkspaceProfileBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(match);
        match.Validate();
        _profiles.Add(CreateProfile(name, match, configure));
        return this;
    }

    /// <summary>Defines the profile used when no predicate matches.</summary>
    public UiWorkspaceBuilder Fallback(string name, Action<UiWorkspaceProfileBuilder> configure)
    {
        SetFallback(CreateProfile(name, null, configure));
        return this;
    }

    /// <summary>Uses a dynamic profile with a centered content area and symmetrical side rails as the fallback.</summary>
    public UiWorkspaceBuilder FiveZoneFallback(string name, UiFiveZoneWorkspaceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        options ??= new();
        var probe = UiWorkspaceLayout.Measure(1, options.ContentWidth, options.MinimumRailWidth, options.MaximumRailWidth,
            options.AuxiliaryWidth, options.Gap);
        if (probe.Width == 0) throw new ArgumentException("Five-zone dimensions must be finite and valid.", nameof(options));
        if (_fallback is not null || _fiveZones is not null) throw new InvalidOperationException("Only one fallback profile can be configured.");
        _fiveZones = (name, options);
        return this;
    }

    /// <summary>Validates and freezes the definition for use across windows.</summary>
    public UiWorkspaceDefinition Build()
    {
        var factories = new Dictionary<UiWorkspaceSlot, Func<UiWorkspaceServices, View>>(_factories);
        var fallback = _fallback;
        if (_fiveZones is { } five)
        {
            if (!factories.ContainsKey(UiWorkspaceSlots.Content))
                throw new InvalidOperationException("The five-zone profile requires the Content slot.");
            fallback = new(five.Name, null, new FiveZoneProfile(five.Name, five.Options, factories.Keys).Resolve);
        }
        if (fallback is null) throw new InvalidOperationException("The workspace needs a fallback profile.");
        var profiles = _profiles.Append(fallback).ToArray();
        if (profiles.Select(static profile => profile.Name).Distinct(StringComparer.Ordinal).Count() != profiles.Length)
            throw new InvalidOperationException("Workspace profile names must be distinct.");
        foreach (var profile in profiles)
            WorkspaceResolver.Validate(profile.Resolve(new UiWorkspaceViewport(1, 1, default, default)), factories);
        return new(factories, profiles, fallback, new(_borrowed));
    }

    private void SetFallback(WorkspaceProfile profile)
    {
        if (_fallback is not null || _fiveZones is not null) throw new InvalidOperationException("Only one fallback profile can be configured.");
        _fallback = profile;
    }

    private static WorkspaceProfile CreateProfile(string name, UiWorkspaceMatch? match, Action<UiWorkspaceProfileBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new UiWorkspaceProfileBuilder();
        configure(builder);
        var plan = builder.Build(name);
        return new(name, match, _ => plan);
    }
}

internal sealed record WorkspaceProfile(string Name, UiWorkspaceMatch? Match, Func<UiWorkspaceViewport, WorkspacePlan> Resolve);

internal sealed class WorkspaceGrid
{
    internal static WorkspaceGrid Default { get; } = new([GridLength.Star], [GridLength.Star], 0);

    internal WorkspaceGrid(IEnumerable<GridLength> rows, IEnumerable<GridLength> columns, double spacing)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(columns);
        if (!double.IsFinite(spacing) || spacing < 0) throw new ArgumentOutOfRangeException(nameof(spacing));
        Rows = Array.AsReadOnly(rows.ToArray());
        Columns = Array.AsReadOnly(columns.ToArray());
        if (Rows.Count == 0 || Columns.Count == 0 || Rows.Concat(Columns).Any(track => !double.IsFinite(track.Value) || track.Value < 0))
            throw new ArgumentException("A workspace grid needs non-empty, finite row and column tracks.");
        Spacing = spacing;
    }

    internal IReadOnlyList<GridLength> Rows { get; }
    internal IReadOnlyList<GridLength> Columns { get; }
    internal double Spacing { get; }
}

internal sealed record WorkspacePlan(string Name, WorkspaceGrid Root, Dictionary<UiWorkspaceSlot<Grid>, WorkspaceGrid> Groups,
    UiWorkspacePlacement[] Placements, double CompactRailInset = 12);
