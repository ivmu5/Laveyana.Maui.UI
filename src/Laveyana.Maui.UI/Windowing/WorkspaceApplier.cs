namespace Laveyana.Maui.UI.Windowing;

internal sealed class WorkspaceApplier
{
    private readonly Dictionary<UiWorkspaceLayer, Grid> _layers = [];
    private readonly Dictionary<UiWorkspaceSlot, SlotView> _views = [];
    private Dictionary<UiWorkspaceSlot, Destination> _active = [];
    private Dictionary<Grid, WorkspaceGrid> _grids = [];

    internal WorkspaceApplier()
    {
        foreach (var layer in Enum.GetValues<UiWorkspaceLayer>())
        {
            var container = new Grid { InputTransparent = true, CascadeInputTransparent = false };
            _layers.Add(layer, container);
            Root.Children.Add(container);
        }
    }

    internal Grid Root { get; } = new();

    internal TView? Find<TView>(UiWorkspaceSlot<TView> slot) where TView : View =>
        _views.TryGetValue(slot, out var item) ? (TView)item.View : null;

    internal void Apply(WorkspacePlan plan, Func<UiWorkspaceSlot, View> create, Action finish)
    {
        var next = new Dictionary<UiWorkspaceSlot, Destination>();
        var newViews = new Dictionary<UiWorkspaceSlot, SlotView>();
        var known = new HashSet<View>(_views.Values.Select(static value => value.View), ReferenceEqualityComparer.Instance);
        var frames = new HashSet<View>(_views.Values.Select(static value => value.Frame), ReferenceEqualityComparer.Instance);
        var grids = _layers.Values.ToDictionary(static layer => layer, _ => plan.Root);
        foreach (var placement in plan.Placements)
        {
            if (placement.Presentation == UiWorkspacePresentation.Collapsed) continue;
            if (!_views.TryGetValue(placement.Slot, out var view))
            {
                var created = create(placement.Slot);
                if (created.Parent is not null || !known.Add(created))
                    throw new InvalidOperationException($"The factory for '{placement.Slot.Name}' must create an unattached view unique to its slot.");
                view = new(created);
                newViews.Add(placement.Slot, view);
                frames.Add(view.Frame);
            }
            else if (!ReferenceEquals(view.View.Parent, view.Frame) ||
                view.Frame.Parent is { } actual &&
                (!_active.TryGetValue(placement.Slot, out var previously) || !ReferenceEquals(actual, previously.Parent)))
            {
                throw new InvalidOperationException($"The view for '{placement.Slot.Name}' has a parent outside the workspace plan.");
            }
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
        var oldViews = changed.Select(slot => VisualState.Read((_active.TryGetValue(slot, out var old) ? old : next[slot]).Item.Frame)).ToArray();
        var changedGrids = grids.Where(entry => !_grids.TryGetValue(entry.Key, out var previous) || !SameGrid(previous, entry.Value)).ToArray();
        var oldGrids = changedGrids.Select(entry => GridState.Read(entry.Key)).ToArray();
        var input = _layers.Values.Select(static layer => (Layer: layer, layer.InputTransparent, layer.CascadeInputTransparent, layer.IsEnabled)).ToArray();
        try
        {
            foreach (var item in newViews.Values) item.Frame.Children.Add(item.View);
            foreach (var slot in _active.Keys.Reverse())
            {
                var old = _active[slot];
                if (!next.TryGetValue(slot, out var destination) || !ReferenceEquals(old.Parent, destination.Parent))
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
            ApplyLayerInput(next.Values);
            finish();
        }
        catch (Exception failure)
        {
            try
            {
                foreach (var state in oldViews) state.DetachIfMoved();
                foreach (var state in oldGrids) state.Restore();
                foreach (var state in oldViews.OrderBy(static state => state.Index)) state.Restore();
                foreach (var item in newViews.Values) item.Frame.Children.Clear();
                foreach (var layer in input)
                {
                    layer.Layer.InputTransparent = layer.InputTransparent;
                    layer.Layer.CascadeInputTransparent = layer.CascadeInputTransparent;
                    layer.Layer.IsEnabled = layer.IsEnabled;
                }
            }
            catch (Exception rollback)
            {
                throw new AggregateException("Applying and restoring the workspace both failed.", failure, rollback);
            }
            throw;
        }

        foreach (var (slot, view) in newViews) _views.Add(slot, view);
        _active = next;
        _grids = grids;
    }

    internal void Clear()
    {
        foreach (var active in _active.Values.Reverse())
        {
            active.Parent.Children.Remove(active.Item.Frame);
        }
        foreach (var item in _views.Values) item.Frame.Children.Clear();
        _active.Clear();
        _views.Clear();
        _grids.Clear();
    }

    private void ApplyLayerInput(IEnumerable<Destination> placements)
    {
        var occupied = placements.Where(static item => item.Placement.Presentation != UiWorkspacePresentation.Hidden &&
            item.Item.View.IsVisible).Select(static item => item.Placement.Layer).ToHashSet();
        bool modal = occupied.Contains(UiWorkspaceLayer.Modal);
        foreach (var (layer, grid) in _layers)
        {
            bool lower = modal && layer != UiWorkspaceLayer.Modal;
            bool blocked = lower || layer is UiWorkspaceLayer.Background or UiWorkspaceLayer.Underlay;
            grid.CascadeInputTransparent = blocked;
            grid.InputTransparent = blocked || !occupied.Contains(layer) || layer == UiWorkspaceLayer.Overlay;
            grid.IsEnabled = !lower;
        }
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
        internal SlotView(View view) => View = view;

        internal View View { get; }
        internal Grid Frame { get; } = new() { CascadeInputTransparent = true };

        internal void Present(UiWorkspacePlacement placement)
        {
            Grid.SetRow(Frame, placement.Row);
            Grid.SetColumn(Frame, placement.Column);
            Grid.SetRowSpan(Frame, placement.RowSpan);
            Grid.SetColumnSpan(Frame, placement.ColumnSpan);
            bool hidden = placement.Presentation == UiWorkspacePresentation.Hidden;
            Frame.Opacity = hidden ? 0 : 1;
            Frame.InputTransparent = hidden || placement.InputTransparent;
            Frame.HorizontalOptions = placement.HorizontalAlignment ?? LayoutOptions.Fill;
        }
    }

    private sealed record VisualState(Grid Frame, Grid? Parent, int Index, int Row, int Column, int RowSpan,
        int ColumnSpan, double Opacity, bool InputTransparent, LayoutOptions Horizontal)
    {
        internal static VisualState Read(Grid frame)
        {
            var parent = frame.Parent as Grid;
            return new(frame, parent, parent?.Children.IndexOf(frame) ?? -1, Grid.GetRow(frame), Grid.GetColumn(frame),
                Grid.GetRowSpan(frame), Grid.GetColumnSpan(frame), frame.Opacity, frame.InputTransparent, frame.HorizontalOptions);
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
