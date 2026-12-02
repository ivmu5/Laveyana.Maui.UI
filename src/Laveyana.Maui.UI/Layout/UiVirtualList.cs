using Microsoft.Maui.Layouts;

namespace Laveyana.Maui.UI.Layout;

/// <summary>
/// Виртуализированный список фиксированных строк.
/// Для переменной высоты рекомендуется штатный CollectionView.
/// </summary>
public sealed class UiVirtualList<TItem, TRow> : ScrollView where TItem : class where TRow : View
{
    private readonly AbsoluteLayout _canvas = new();
    private readonly Func<TRow> _create;
    private readonly Action<TRow, TItem, int> _bind;
    private readonly Action<TRow> _release;
    private readonly Dictionary<int, TRow> _visible = new();
    private readonly List<int> _outside = new();
    private readonly Stack<TRow> _pool = new();
    private IReadOnlyList<TItem> _items = [];
    private TItem[]? _pendingItems;
    private readonly double _rowHeight, _spacing;
    private readonly int _overscan;
    private bool _refreshing, _refreshAgain, _rebindAgain, _unloaded;

    /// <summary>Количество реально созданных и привязанных строк.</summary>
    public int RealizedCount => _visible.Count;
    /// <summary>Текущий снимок моделей строк.</summary>
    public IReadOnlyList<TItem> Items => _items;

    /// <summary>Виртуализирует список моделей с одинаковой высотой строк.</summary>
    public UiVirtualList(double rowHeight, Func<TRow> create, Action<TRow, TItem, int> bind,
        Action<TRow>? release = null, double spacing = 5, int overscan = 2)
    {
        if (!double.IsFinite(rowHeight) || rowHeight <= 0) throw new ArgumentOutOfRangeException(nameof(rowHeight));
        if (!double.IsFinite(spacing) || spacing < 0) throw new ArgumentOutOfRangeException(nameof(spacing));
        ArgumentOutOfRangeException.ThrowIfNegative(overscan);
        _create = create ?? throw new ArgumentNullException(nameof(create));
        _bind = bind ?? throw new ArgumentNullException(nameof(bind));
        _release = release ?? (_ => { });
        _rowHeight = rowHeight;
        _spacing = spacing;
        _overscan = overscan;
        _canvas.VerticalOptions = LayoutOptions.Start;
        Content = _canvas;
        Scrolled += (_, _) => RefreshCore(stateChanged: true);
        SizeChanged += (_, _) => RefreshCore(stateChanged: true);
        Unloaded += (_, _) => { _unloaded = true; RefreshCore(stateChanged: true); };
        Loaded += (_, _) => { _unloaded = false; RefreshCore(stateChanged: true); };
    }

    /// <summary>Заменяет модели, пересоздавая текущие привязки.</summary>
    public void SetItems(IReadOnlyList<TItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var snapshot = items.ToArray();
        var seen = new HashSet<TItem>(snapshot.Length, ReferenceEqualityComparer.Instance);
        foreach (TItem item in snapshot)
        {
            if (item is null) throw new ArgumentException("Items must not be null.", nameof(items));
            if (!seen.Add(item)) throw new ArgumentException("Items must be distinct instances.", nameof(items));
        }
        if (_refreshing && SameReferences(snapshot, _pendingItems ?? _items))
        {
            _rebindAgain = true;
            return;
        }
        _pendingItems = snapshot;
        RefreshCore(stateChanged: true);
    }

    /// <summary>Rebinds visible rows. Requests made by callbacks are coalesced.</summary>
    public void Refresh() => RefreshCore(stateChanged: false);

    private static bool SameReferences(IReadOnlyList<TItem> left, IReadOnlyList<TItem> right)
    {
        if (left.Count != right.Count) return false;
        for (int i = 0; i < left.Count; i++)
            if (!ReferenceEquals(left[i], right[i])) return false;
        return true;
    }

    private void RefreshCore(bool stateChanged)
    {
        if (_refreshing)
        {
            if (stateChanged) _refreshAgain = true;
            else _rebindAgain = true;
            return;
        }
        _refreshing = true;
        try
        {
            bool allowRebind = true;
            bool rebind = !stateChanged;
            do
            {
                _refreshAgain = false;
                _rebindAgain = false;
                IReadOnlyList<TItem>? previous = null;
                if (_pendingItems is { } items)
                {
                    _pendingItems = null;
                    previous = _items;
                    _items = items;
                    double extent = UiVirtualListMath.Extent(items.Length, _rowHeight, _spacing);
                    if (_canvas.HeightRequest != extent) _canvas.HeightRequest = extent;
                }
                if (_unloaded)
                {
                    DetachAll();
                    _pool.Clear();
                }
                else UpdateVisible(rebind, previous);
                // Honor a nested explicit refresh once. Otherwise a bind
                // callback that always requests a rebind never yields control.
                rebind = _rebindAgain && allowRebind;
                if (rebind)
                {
                    allowRebind = false;
                    _refreshAgain = true;
                }
            } while (_refreshAgain);
        }
        finally { _refreshing = false; }
    }

    private void UpdateVisible(bool rebind, IReadOnlyList<TItem>? previous)
    {
        var (first, end) = UiVirtualListMath.Range(_items.Count, ScrollY, Height, _rowHeight, _spacing, _overscan);
        _outside.Clear();
        foreach (var index in _visible.Keys)
            if (index < first || index >= end) _outside.Add(index);
        foreach (int index in _outside)
        {
            TRow row = _visible[index];
            _release(row);
            _canvas.Children.Remove(row);
            _visible.Remove(index);
            _pool.Push(row);
        }
        for (int index = first; index < end; index++)
        {
            if (!_visible.TryGetValue(index, out var row))
            {
                row = _pool.TryPop(out var reused) ? reused : _create();
                row.HeightRequest = _rowHeight;
                AbsoluteLayout.SetLayoutFlags(row, AbsoluteLayoutFlags.WidthProportional);
                _canvas.Children.Add(row);
                _visible.Add(index, row);
                AbsoluteLayout.SetLayoutBounds(row, new Rect(0, index * (_rowHeight + _spacing), 1, _rowHeight));
                _bind(row, _items[index], index);
                continue;
            }
            if (previous is not null && !ReferenceEquals(previous[index], _items[index]))
                _release(row);
            if (rebind || previous is not null)
                _bind(row, _items[index], index);
        }
        while (_pool.Count > end - first) _pool.Pop();
    }

    private void DetachAll()
    {
        foreach (var row in _visible.Values)
        {
            _release(row);
            _canvas.Children.Remove(row);
            _pool.Push(row);
        }
        _visible.Clear();
    }
}
