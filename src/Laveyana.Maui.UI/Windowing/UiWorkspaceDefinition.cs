using Laveyana.Maui.UI.Layout;

namespace Laveyana.Maui.UI.Windowing;

/// <summary>Provides the resolved profile, grid, and placements for a client area.</summary>
public sealed class UiWorkspaceLayoutPlan
{
    internal UiWorkspaceLayoutPlan(WorkspacePlan plan)
    {
        Plan = plan;
        Placements = Array.AsReadOnly(plan.Placements);
    }

    internal WorkspacePlan Plan { get; }

    /// <summary>Gets the name of the selected profile.</summary>
    public string Profile => Plan.Name;

    /// <summary>Gets the root grid's row dimensions.</summary>
    public IReadOnlyList<GridLength> Rows => Plan.Root.Rows;

    /// <summary>Gets the root grid's column dimensions.</summary>
    public IReadOnlyList<GridLength> Columns => Plan.Root.Columns;

    /// <summary>Gets placements in parent-before-child order.</summary>
    public IReadOnlyList<UiWorkspacePlacement> Placements { get; }
}

/// <summary>Represents validated workspace configuration shared by independent windows.</summary>
public sealed class UiWorkspaceDefinition
{
    private readonly Dictionary<UiWorkspaceSlot, Func<UiWorkspaceServices, View>> _factories;
    private readonly WorkspaceProfile[] _profiles;
    private readonly WorkspaceProfile _fallback;
    private readonly HashSet<UiWorkspaceSlot> _borrowed;

    internal UiWorkspaceDefinition(Dictionary<UiWorkspaceSlot, Func<UiWorkspaceServices, View>> factories,
        WorkspaceProfile[] profiles, WorkspaceProfile fallback, HashSet<UiWorkspaceSlot> borrowed) =>
        (_factories, _profiles, _fallback, _borrowed) = (factories, profiles, fallback, borrowed);

    internal bool OwnsView(UiWorkspaceSlot slot) => !_borrowed.Contains(slot);

    /// <summary>Resolves the first matching profile or the configured fallback.</summary>
    public UiWorkspaceLayoutPlan Resolve(UiWorkspaceViewport viewport, UiWorkspacePageOptions? page = null)
    {
        if (!double.IsFinite(viewport.Width) || !double.IsFinite(viewport.Height) || viewport.Width <= 0 || viewport.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewport));
        ValidatePage(page);

        WorkspaceProfile profile;
        if (page?.Profile is { } requested)
        {
            profile = _profiles.FirstOrDefault(candidate => candidate.Name == requested)
                ?? throw new ArgumentException($"Unknown workspace profile '{requested}'.", nameof(page));
        }
        else profile = _profiles.FirstOrDefault(candidate => candidate.Match?.Accepts(viewport) == true) ?? _fallback;

        var resolved = profile.Resolve(viewport);
        if (page is not null) resolved = page.ResolveLayout(resolved, viewport);
        var ordered = WorkspaceResolver.Validate(resolved, _factories, page);
        return new UiWorkspaceLayoutPlan(resolved with { Placements = ordered });
    }

    internal void ValidatePage(UiWorkspacePageOptions? page)
    {
        if (page is null) return;
        if (page.Profile is { } profile && !_profiles.Any(candidate => candidate.Name == profile))
            throw new ArgumentException($"Unknown workspace profile '{profile}'.", nameof(page));
        if (page.OverriddenSlots.Any(slot => !_factories.ContainsKey(slot) && !page.Sections.ContainsKey(slot)))
            throw new ArgumentException("Page overrides use registered workspace or page slots.", nameof(page));
        var names = new HashSet<string>(_factories.Keys.Select(static slot => slot.Name), StringComparer.Ordinal);
        foreach (var slot in page.Sections.Keys)
            if (!_factories.ContainsKey(slot) && !names.Add(slot.Name))
                throw new ArgumentException($"Page slot '{slot.Name}' conflicts with a different registered slot.", nameof(page));
    }

    internal View CreateView(UiWorkspaceSlot slot, UiWorkspaceServices context) =>
        _factories[slot](context) ?? throw new InvalidOperationException($"The factory for '{slot.Name}' returned null.");
}

internal static class WorkspaceResolver
{
    internal static UiWorkspacePlacement[] Validate(WorkspacePlan plan, IReadOnlyDictionary<UiWorkspaceSlot, Func<UiWorkspaceServices, View>> factories,
        UiWorkspacePageOptions? page = null)
    {
        var index = new Dictionary<UiWorkspaceSlot, UiWorkspacePlacement>();
        foreach (var placement in plan.Placements)
        {
            if (!factories.ContainsKey(placement.Slot) && page?.Sections.ContainsKey(placement.Slot) != true)
                throw new InvalidOperationException($"The workspace slot '{placement.Slot.Name}' has no view factory.");
            if (!index.TryAdd(placement.Slot, placement))
                throw new InvalidOperationException($"The workspace slot '{placement.Slot.Name}' appears twice in profile '{plan.Name}'.");
            if (!Enum.IsDefined(placement.Layer) || !Enum.IsDefined(placement.Presentation) ||
                placement.Presentation == UiWorkspacePresentation.Inline && placement.Parent is null)
                throw new InvalidOperationException($"The workspace slot '{placement.Slot.Name}' has an invalid presentation.");
        }

        var children = new Dictionary<UiWorkspaceSlot, List<UiWorkspacePlacement>>();
        var ready = new Queue<UiWorkspacePlacement>();
        foreach (var placement in plan.Placements)
        {
            var grid = plan.Root;
            if (placement.Parent is { } group)
            {
                if (!index.TryGetValue(group, out var parent) || parent.Layer != placement.Layer ||
                    !plan.Groups.TryGetValue(group, out grid))
                    throw new InvalidOperationException($"The inline parent of '{placement.Slot.Name}' needs a grid in the same layer.");
                if (!children.TryGetValue(group, out var dependents)) children.Add(group, dependents = []);
                dependents.Add(placement);
            }
            else ready.Enqueue(placement);

            if (placement.Row < 0 || placement.Column < 0 || placement.RowSpan < 1 || placement.ColumnSpan < 1 ||
                placement.RowSpan > grid.Rows.Count - placement.Row || placement.ColumnSpan > grid.Columns.Count - placement.Column)
                throw new InvalidOperationException($"The placement of '{placement.Slot.Name}' is outside its grid.");
        }

        foreach (var group in plan.Groups.Keys)
            if (!index.ContainsKey(group)) throw new InvalidOperationException($"Grid slot '{group.Name}' needs a placement.");

        var ordered = new List<UiWorkspacePlacement>(index.Count);
        while (ready.TryDequeue(out var placement))
        {
            ordered.Add(placement);
            if (children.TryGetValue(placement.Slot, out var dependents))
                foreach (var child in dependents) ready.Enqueue(child);
        }
        if (ordered.Count != index.Count)
            throw new InvalidOperationException($"Profile '{plan.Name}' contains a cycle in its grid slots.");

        var visible = ApplyVisibility(ordered.ToArray(), page);
        var occupied = new List<UiWorkspacePlacement>();
        foreach (var placement in visible)
        {
            if (placement.Presentation is UiWorkspacePresentation.Overlay or UiWorkspacePresentation.Collapsed) continue;
            foreach (var other in occupied)
                if (ReferenceEquals(placement.Parent, other.Parent) && placement.Layer == other.Layer && Intersects(placement, other))
                    throw new InvalidOperationException($"Slots '{other.Slot.Name}' and '{placement.Slot.Name}' overlap.");
            occupied.Add(placement);
        }
        return visible;
    }

    internal static UiWorkspacePlacement[] ApplyVisibility(UiWorkspacePlacement[] ordered, UiWorkspacePageOptions? page)
    {
        var visibility = new Dictionary<UiWorkspaceSlot, UiWorkspacePresentation>();
        for (int i = 0; i < ordered.Length; i++)
        {
            var placement = ordered[i];
            var requested = page?.VisibilityOf(placement.Slot) ?? UiWorkspaceVisibility.Default;
            var presentation = requested switch
            {
                UiWorkspaceVisibility.Collapse => UiWorkspacePresentation.Collapsed,
                UiWorkspaceVisibility.Reserve when placement.Presentation != UiWorkspacePresentation.Collapsed => UiWorkspacePresentation.Hidden,
                _ => placement.Presentation,
            };
            if (placement.Parent is { } group)
            {
                if (visibility[group] == UiWorkspacePresentation.Collapsed) presentation = UiWorkspacePresentation.Collapsed;
                else if (visibility[group] == UiWorkspacePresentation.Hidden && presentation != UiWorkspacePresentation.Collapsed)
                    presentation = UiWorkspacePresentation.Hidden;
            }
            visibility.Add(placement.Slot, presentation);
            if (presentation != placement.Presentation) ordered[i] = placement with { Presentation = presentation };
        }
        return ordered;
    }

    private static bool Intersects(UiWorkspacePlacement first, UiWorkspacePlacement second) =>
        first.Row < second.Row + second.RowSpan && second.Row < first.Row + first.RowSpan &&
        first.Column < second.Column + second.ColumnSpan && second.Column < first.Column + first.ColumnSpan;
}

internal sealed class FiveZoneProfile(string name, UiFiveZoneWorkspaceOptions options, IEnumerable<UiWorkspaceSlot> slots)
{
    private readonly HashSet<UiWorkspaceSlot> _slots = new(slots);

    internal WorkspacePlan Resolve(UiWorkspaceViewport viewport)
    {
        var geometry = UiWorkspaceLayout.Measure(viewport.Width, options.ContentWidth, options.MinimumRailWidth,
            options.MaximumRailWidth, options.AuxiliaryWidth, options.Gap,
            options.AllowPortraitRails || viewport.Orientation == UiWorkspaceOrientation.Landscape);
        GridLength railGap = new(geometry.HasRails ? geometry.Gap : 0);
        GridLength auxiliaryGap = new(geometry.HasAuxiliary ? geometry.Gap : 0);
        GridLength[] columns =
        [
            GridLength.Star, new(geometry.AuxiliaryWidth), auxiliaryGap, new(geometry.RailWidth), railGap,
            new(geometry.ContentWidth), railGap, new(geometry.RailWidth), auxiliaryGap, new(geometry.AuxiliaryWidth), GridLength.Star,
        ];
        bool header = _slots.Contains(UiWorkspaceSlots.Header);
        int row = header ? 1 : 0;
        var grid = new WorkspaceGrid(header ? [GridLength.Auto, GridLength.Star] : [GridLength.Star], columns, 0);
        var placements = new List<UiWorkspacePlacement>();
        if (header) placements.Add(new(UiWorkspaceSlots.Header, Column: 1, ColumnSpan: 9));
        placements.Add(new(UiWorkspaceSlots.Content, row, 5));
        AddRail(UiWorkspaceSlots.Navigation, 3, geometry.HasRails);
        AddRail(UiWorkspaceSlots.Actions, 7, geometry.HasRails);
        AddAuxiliary(UiWorkspaceSlots.NotificationExit, 1, LayoutOptions.Start);
        AddAuxiliary(UiWorkspaceSlots.CompactOperations, 9, LayoutOptions.End);
        double compactInset = geometry.HasAuxiliary && geometry.AuxiliaryWidth >= 64
            ? Math.Max(0, viewport.Width - geometry.TrailingX - geometry.AuxiliaryWidth) : 12;
        return new(name, grid, [], placements.ToArray(), compactInset);

        void AddRail(UiWorkspaceSlot slot, int column, bool hasRail)
        {
            if (_slots.Contains(slot))
                placements.Add(new(slot, row, column, Presentation: hasRail ? UiWorkspacePresentation.Grid : UiWorkspacePresentation.Collapsed));
        }

        void AddAuxiliary(UiWorkspaceSlot slot, int column, LayoutOptions alignment)
        {
            if (!_slots.Contains(slot)) return;
            if (!geometry.HasAuxiliary && options.OverlayAuxiliaryWhenCompact)
            {
                placements.Add(new(slot, row, 0, ColumnSpan: columns.Length, Layer: UiWorkspaceLayer.Overlay,
                    Presentation: UiWorkspacePresentation.Overlay, HorizontalAlignment: alignment));
                return;
            }
            AddRail(slot, column, geometry.HasAuxiliary);
        }
    }
}
