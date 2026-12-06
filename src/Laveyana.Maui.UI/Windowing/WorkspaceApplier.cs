using MauiLayout = Microsoft.Maui.Controls.Layout;

namespace Laveyana.Maui.UI.Windowing;

internal sealed class WorkspaceApplier
{
    private readonly Dictionary<UiWorkspaceLayer, Grid> _layers = [];
    private readonly Dictionary<UiWorkspaceSlot, SlotView> _views = [];
    private Dictionary<UiWorkspaceSlot, SlotView> _pageViews = [];
    private readonly List<MauiLayout> _floatingBelowModal = [];
    private Dictionary<UiWorkspaceSlot, Destination> _active = [];
    private Dictionary<Grid, WorkspaceGrid> _grids = [];
    private bool _hostedModal;
    private bool _modalInputFault;
    private bool _faulted;

    internal WorkspaceApplier()
    {
        foreach (var layer in Enum.GetValues<UiWorkspaceLayer>())
        {
            var container = new Grid { ZIndex = (int)layer * 10, InputTransparent = true, CascadeInputTransparent = false };
            _layers.Add(layer, container);
            Root.Children.Add(container);
        }
    }

    internal Grid Root { get; } = new();

    internal void AttachSurface(MauiLayout surface, UiWorkspaceLayer layer, int order)
    {
        surface.ZIndex = (int)layer * 10 + order;
        if (layer == UiWorkspaceLayer.Overlay)
        {
            ApplySurfaceInput(surface, _hostedModal || IsPlanModal(_active.Values));
            _floatingBelowModal.Add(surface);
        }
        Root.Children.Add(surface);
    }

    internal void SetHostedModal(bool active)
    {
        if (active == _hostedModal && !_modalInputFault) return;
        _hostedModal = active;
        try { ApplyLayerInput(_active.Values, isolate: true); _modalInputFault = false; }
        catch { _modalInputFault = true; throw; }
    }

    internal bool IsInModalLayer(VisualElement view)
    {
        for (Element? element = view; element is not null; element = element.Parent)
            if (ReferenceEquals(element, _layers[UiWorkspaceLayer.Modal])) return true;
        return false;
    }

    internal TView? Find<TView>(UiWorkspaceSlot<TView> slot) where TView : View =>
        _pageViews.TryGetValue(slot, out var page) ? (TView)page.View :
        _views.TryGetValue(slot, out var item) ? (TView)item.View : null;

    internal bool IsVisible(UiWorkspaceSlot slot) => _active.TryGetValue(slot, out var item) &&
        item.Placement.Presentation != UiWorkspacePresentation.Hidden && item.Item.View.IsVisible;

    internal void Apply(WorkspacePlan plan, Func<UiWorkspaceSlot, View> create, Action finish,
        Action<VisualElement, bool>? appearance = null, IReadOnlyDictionary<UiWorkspaceSlot, View>? pageSections = null,
        Action<Exception>? report = null, Func<UiWorkspaceSlot, bool>? ownsView = null,
        Action<View>? release = null)
    {
        if (_faulted) throw new InvalidOperationException("The workspace layout could not be restored; recreate the window.");
        var newViews = new Dictionary<UiWorkspaceSlot, SlotView>();
        var newPageViews = new List<SlotView>();
        try
        {
            ApplyCore(plan, create, finish, appearance, pageSections, report, ownsView, newViews, newPageViews);
        }
        catch (Exception failure)
        {
            var errors = new List<Exception> { failure };
            foreach (var item in newViews.Values.Concat(newPageViews).Reverse())
            {
                Attempt(errors, () => DetachFrame(item));
                Attempt(errors, () => DetachView(item));
                if (item.Owned && release is not null) Attempt(errors, () => release(item.View));
            }
            if (errors.Count > 1)
            {
                _faulted = true;
                throw new AggregateException("Workspace preparation or cleanup failed.", errors);
            }
            throw;
        }
    }

    private void ApplyCore(WorkspacePlan plan, Func<UiWorkspaceSlot, View> create, Action finish,
        Action<VisualElement, bool>? appearance, IReadOnlyDictionary<UiWorkspaceSlot, View>? pageSections,
        Action<Exception>? report, Func<UiWorkspaceSlot, bool>? ownsView,
        Dictionary<UiWorkspaceSlot, SlotView> newViews, List<SlotView> newPageViews)
    {
        var next = new Dictionary<UiWorkspaceSlot, Destination>();
        var nextPageViews = new Dictionary<UiWorkspaceSlot, SlotView>();
        var known = new HashSet<View>(_views.Values.Concat(_pageViews.Values).Select(static value => value.View), ReferenceEqualityComparer.Instance);
        var frames = new HashSet<View>(_views.Values.Concat(_pageViews.Values).Select(static value => value.Frame), ReferenceEqualityComparer.Instance);
        var grids = _layers.Values.ToDictionary(static layer => layer, _ => plan.Root);
        foreach (var placement in plan.Placements)
        {
            if (placement.Presentation == UiWorkspacePresentation.Collapsed) continue;
            SlotView view;
            bool pageOwned = pageSections is not null && pageSections.ContainsKey(placement.Slot);
            if (pageOwned)
            {
                var supplied = pageSections![placement.Slot];
                if (_pageViews.TryGetValue(placement.Slot, out var retained) && ReferenceEquals(retained.View, supplied))
                    view = retained;
                else
                {
                    if (supplied.Parent is not null || !known.Add(supplied))
                        throw new InvalidOperationException($"The page section '{placement.Slot.Name}' must be an unattached, unique view.");
                    view = new(supplied);
                    newPageViews.Add(view);
                    frames.Add(view.Frame);
                }
                nextPageViews.Add(placement.Slot, view);
            }
            else if (_views.TryGetValue(placement.Slot, out var permanent))
                view = permanent;
            else
            {
                var created = create(placement.Slot);
                if (created.Parent is not null || pageSections?.Values.Any(value => ReferenceEquals(value, created)) == true || !known.Add(created))
                    throw new InvalidOperationException($"The factory for '{placement.Slot.Name}' must create an unattached view unique to its slot.");
                view = new(created, ownsView?.Invoke(placement.Slot) ?? true);
                newViews.Add(placement.Slot, view);
                frames.Add(view.Frame);
            }

            bool fresh = newViews.ContainsKey(placement.Slot) || newPageViews.Contains(view);
            if (!fresh && (!ReferenceEquals(view.View.Parent, view.Frame) ||
                view.Frame.Parent is { } actual &&
                (!_active.TryGetValue(placement.Slot, out var previously) ||
                 !ReferenceEquals(previously.Item, view) || !ReferenceEquals(actual, previously.Parent))))
                throw new InvalidOperationException($"The view for '{placement.Slot.Name}' has a parent outside the workspace plan.");
            var parent = placement.Parent is null ? _layers[placement.Layer] : (Grid)next[placement.Parent].Item.View;
            next.Add(placement.Slot, new(placement, parent, view));
            if (placement.Slot is UiWorkspaceSlot<Grid> slot && plan.Groups.TryGetValue(slot, out var spec))
            {
                var group = (Grid)view.View;
                if (group.Children.Any(child => child is not View childView || !frames.Contains(childView)))
                    throw new InvalidOperationException($"Grid '{slot.Name}' contains children outside the workspace definition.");
                grids.Add(group, spec);
            }
        }

        // Record geometry and presentation only when a planned change needs to touch them.
        var changed = new HashSet<UiWorkspaceSlot>(_active.Keys);
        changed.UnionWith(next.Keys);
        changed.RemoveWhere(slot => _active.TryGetValue(slot, out var before) && next.TryGetValue(slot, out var after) && before == after);
        var oldViews = changed.SelectMany(slot =>
        {
            var affected = new List<Grid>(2);
            if (_active.TryGetValue(slot, out var old)) affected.Add(old.Item.Frame);
            if (next.TryGetValue(slot, out var replacement) && !affected.Contains(replacement.Item.Frame))
                affected.Add(replacement.Item.Frame);
            return affected;
        }).Select(VisualState.Read).ToArray();
        var retired = _pageViews.Where(pair => !nextPageViews.TryGetValue(pair.Key, out var retained) ||
            !ReferenceEquals(pair.Value, retained)).Select(static pair => pair.Value).ToArray();
        var createdViews = newViews.Values.Concat(newPageViews).ToArray();
        var changedGrids = grids.Where(entry => !_grids.TryGetValue(entry.Key, out var previous) || !SameGrid(previous, entry.Value)).ToArray();
        var oldGrids = changedGrids.Select(entry => GridState.Read(entry.Key)).ToArray();
        var input = _layers.Values.Cast<MauiLayout>().Concat(_floatingBelowModal)
            .Select(static layer => (Layer: layer, layer.InputTransparent, layer.CascadeInputTransparent, layer.IsEnabled)).ToArray();
        try
        {
            foreach (var item in createdViews) item.Frame.Children.Add(item.View);
            foreach (var slot in _active.Keys.Reverse())
            {
                var old = _active[slot];
                if (!next.TryGetValue(slot, out var destination) || !ReferenceEquals(old.Parent, destination.Parent) ||
                    !ReferenceEquals(old.Item, destination.Item))
                    old.Parent.Children.Remove(old.Item.Frame);
            }
            foreach (var (grid, spec) in changedGrids) UpdateGrid(grid, spec.Rows, spec.Columns, spec.Spacing, spec.Spacing);
            foreach (var (slot, destination) in next)
            {
                if (!changed.Contains(slot)) continue;
                destination.Item.Present(destination.Placement);
                if (!destination.Parent.Children.Contains(destination.Item.Frame))
                    destination.Parent.Children.Add(destination.Item.Frame);
            }
            foreach (var item in retired) item.Frame.Children.Remove(item.View);
            ApplyLayerInput(next.Values);
            finish();
        }
        catch (Exception failure)
        {
            var errors = new List<Exception> { failure };
            foreach (var state in oldViews) Attempt(errors, state.DetachIfMoved);
            foreach (var item in retired)
                Attempt(errors, () =>
                {
                    if (!item.Frame.Children.Contains(item.View)) item.Frame.Children.Add(item.View);
                });
            foreach (var state in oldGrids) Attempt(errors, state.Restore);
            foreach (var state in oldViews.OrderBy(static state => state.Index)) Attempt(errors, state.Restore);
            foreach (var item in createdViews) Attempt(errors, () => DetachView(item));
            foreach (var layer in input)
            {
                Attempt(errors, () => layer.Layer.InputTransparent = layer.InputTransparent);
                Attempt(errors, () => layer.Layer.CascadeInputTransparent = layer.CascadeInputTransparent);
                Attempt(errors, () => layer.Layer.IsEnabled = layer.IsEnabled);
            }
            if (errors.Count != 1)
            {
                _faulted = true;
                throw new AggregateException("Applying and restoring the workspace both failed.", errors);
            }
            throw;
        }

        foreach (var (slot, view) in newViews) _views.Add(slot, view);
        var previousPlan = _active;
        _active = next;
        _pageViews = nextPageViews;
        _grids = grids;
        if (appearance is null || previousPlan.Count == 0) return;
        foreach (var slot in changed)
        {
            previousPlan.TryGetValue(slot, out var previous);
            next.TryGetValue(slot, out var destination);
            bool wasShown = previous is not null && previous.Placement.Presentation != UiWorkspacePresentation.Hidden;
            bool shown = destination is not null && destination.Placement.Presentation != UiWorkspacePresentation.Hidden;
            try
            {
                if (previous is not null && destination is not null && !ReferenceEquals(previous.Item, destination.Item))
                {
                    if (wasShown) appearance(previous.Item.Frame, false);
                    if (shown) appearance(destination.Item.Frame, true);
                }
                else if (shown != wasShown) appearance((destination ?? previous)!.Item.Frame, shown);
            }
            catch (Exception failure) { report?.Invoke(failure); }
        }
    }

    // At shutdown do not render a fallback profile (which could construct new window views).
    // Remove nested frames first, then detach page-owned sections before the presenter releases them.
    internal void DetachPageSections(List<Exception> failures)
    {
        foreach (var active in _active.Values.Reverse())
            Attempt(failures, () => DetachFrame(active.Item));
        foreach (var item in _pageViews.Values)
            Attempt(failures, () => DetachView(item));
        _pageViews.Clear();
        _active.Clear();
        _grids.Clear();
    }

    internal void Clear(List<Exception> failures, Action<View> release)
    {
        DetachPageSections(failures);
        foreach (var item in _views.Values.Reverse())
        {
            Attempt(failures, () => DetachFrame(item));
            Attempt(failures, () => DetachView(item));
            if (item.Owned) Attempt(failures, () => release(item.View));
        }
        _views.Clear();
        _floatingBelowModal.Clear();
        foreach (var child in Root.Children.ToArray())
            Attempt(failures, () => Root.Children.Remove(child));
    }

    private static void DetachView(SlotView item)
    {
        if (item.Frame.Children.Contains(item.View)) item.Frame.Children.Remove(item.View);
    }

    private static void DetachFrame(SlotView item)
    {
        if (item.Frame.Parent is Grid parent) parent.Children.Remove(item.Frame);
    }

    private static void Attempt(List<Exception> failures, Action action)
    {
        try { action(); }
        catch (Exception failure) { failures.Add(failure); }
    }

    private void ApplyLayerInput(IEnumerable<Destination> placements, bool isolate = false)
    {
        var occupied = placements.Where(static item => item.Placement.Presentation != UiWorkspacePresentation.Hidden &&
            item.Item.View.IsVisible).Select(static item => item.Placement.Layer).ToHashSet();
        bool modal = occupied.Contains(UiWorkspaceLayer.Modal);
        List<Exception>? failures = isolate ? [] : null;
        foreach (var (layer, grid) in _layers)
        {
            bool lower = _hostedModal || modal && layer != UiWorkspaceLayer.Modal;
            bool blocked = lower || layer is UiWorkspaceLayer.Background or UiWorkspaceLayer.Underlay;
            bool transparent = blocked || !occupied.Contains(layer) || layer == UiWorkspaceLayer.Overlay;
            if (failures is null)
            {
                grid.CascadeInputTransparent = blocked;
                grid.InputTransparent = transparent;
                grid.IsEnabled = !lower;
            }
            else
            {
                Attempt(failures, () => grid.CascadeInputTransparent = blocked);
                Attempt(failures, () => grid.InputTransparent = transparent);
                Attempt(failures, () => grid.IsEnabled = !lower);
            }
        }
        foreach (var surface in _floatingBelowModal)
        {
            if (failures is null) ApplySurfaceInput(surface, modal || _hostedModal);
            else
            {
                Attempt(failures, () => surface.InputTransparent = true);
                Attempt(failures, () => surface.CascadeInputTransparent = modal || _hostedModal);
                Attempt(failures, () => surface.IsEnabled = !(modal || _hostedModal));
            }
        }
        if (failures is { Count: > 0 }) throw new AggregateException(failures).Flatten();
    }

    private static bool IsPlanModal(IEnumerable<Destination> placements) =>
        placements.Any(static item => item.Placement.Layer == UiWorkspaceLayer.Modal &&
            item.Placement.Presentation != UiWorkspacePresentation.Hidden && item.Item.View.IsVisible);

    private static void ApplySurfaceInput(MauiLayout surface, bool blocked)
    {
        surface.InputTransparent = true;
        surface.CascadeInputTransparent = blocked;
        surface.IsEnabled = !blocked;
    }

    private static bool SameGrid(WorkspaceGrid left, WorkspaceGrid right) => left.Spacing == right.Spacing &&
        left.Rows.SequenceEqual(right.Rows) && left.Columns.SequenceEqual(right.Columns);

    private static void UpdateGrid(Grid grid, IEnumerable<GridLength> rows, IEnumerable<GridLength> columns, double rowSpacing, double columnSpacing)
    {
        grid.RowDefinitions = new RowDefinitionCollection(rows.Select(static height => new RowDefinition(height)).ToArray());
        grid.ColumnDefinitions = new ColumnDefinitionCollection(columns.Select(static width => new ColumnDefinition(width)).ToArray());
        grid.RowSpacing = rowSpacing;
        grid.ColumnSpacing = columnSpacing;
    }

    private sealed record Destination(UiWorkspacePlacement Placement, Grid Parent, SlotView Item);

    private sealed class SlotView
    {
        internal SlotView(View view, bool owned = false) => (View, Owned) = (view, owned);

        internal bool Owned { get; }

        internal View View { get; }
        internal Grid Frame { get; } = new() { CascadeInputTransparent = true };

        internal void Present(UiWorkspacePlacement placement)
        {
            Grid.SetRow(Frame, placement.Row);
            Grid.SetColumn(Frame, placement.Column);
            Grid.SetRowSpan(Frame, placement.RowSpan);
            Grid.SetColumnSpan(Frame, placement.ColumnSpan);
            bool hidden = placement.Presentation == UiWorkspacePresentation.Hidden;
            if (hidden) Frame.Opacity = 0;
            else if (Frame.Opacity == 0) Frame.Opacity = 1;
            Frame.InputTransparent = hidden || placement.InputTransparent;
            Frame.IsEnabled = !hidden;
            Frame.HorizontalOptions = placement.HorizontalAlignment ?? LayoutOptions.Fill;
        }
    }

    private sealed record VisualState(Grid Frame, Grid? Parent, int Index, int Row, int Column, int RowSpan,
        int ColumnSpan, double Opacity, bool InputTransparent, bool IsEnabled, LayoutOptions Horizontal)
    {
        internal static VisualState Read(Grid frame)
        {
            var parent = frame.Parent as Grid;
            return new(frame, parent, parent?.Children.IndexOf(frame) ?? -1, Grid.GetRow(frame), Grid.GetColumn(frame),
                Grid.GetRowSpan(frame), Grid.GetColumnSpan(frame), frame.Opacity, frame.InputTransparent, frame.IsEnabled, frame.HorizontalOptions);
        }

        internal void DetachIfMoved()
        {
            if (Frame.Parent is Grid parent && !ReferenceEquals(parent, Parent))
                parent.Children.Remove(Frame);
        }

        internal void Restore()
        {
            Grid.SetRow(Frame, Row);
            Grid.SetColumn(Frame, Column);
            Grid.SetRowSpan(Frame, RowSpan);
            Grid.SetColumnSpan(Frame, ColumnSpan);
            Frame.Opacity = Opacity;
            Frame.InputTransparent = InputTransparent;
            Frame.IsEnabled = IsEnabled;
            Frame.HorizontalOptions = Horizontal;
            if (Parent is not null && !Parent.Children.Contains(Frame))
                Parent.Children.Insert(Math.Clamp(Index, 0, Parent.Children.Count), Frame);
        }
    }

    private sealed record GridState(Grid Grid, GridLength[] Rows, GridLength[] Columns, double RowSpacing, double ColumnSpacing)
    {
        internal static GridState Read(Grid grid) => new(grid, grid.RowDefinitions.Select(row => row.Height).ToArray(),
            grid.ColumnDefinitions.Select(column => column.Width).ToArray(), grid.RowSpacing, grid.ColumnSpacing);

        internal void Restore() => UpdateGrid(Grid, Rows, Columns, RowSpacing, ColumnSpacing);
    }
}
