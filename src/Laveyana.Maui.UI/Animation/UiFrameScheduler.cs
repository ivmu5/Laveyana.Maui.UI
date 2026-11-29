namespace Laveyana.Maui.UI.Animation;

/// <summary>Shares a display source among components owned by one UI thread or window.</summary>
/// <remarks>Call this API and deliver source ticks on the owning UI thread.</remarks>
public sealed class UiFrameScheduler : IDisposable
{
    private readonly Func<Action<double>, IDisposable> _start;
    private readonly List<Subscription> _subscriptions = new();
    private IDisposable? _source;
    private bool _starting, _ticking, _disposed, _needsCompaction;
    private int _generation;

    /// <summary>Creates a scheduler with a source that starts on the first subscription.</summary>
    /// <param name="start">Starts delivery of monotonic seconds and returns the source lifetime.</param>
    public UiFrameScheduler(Func<Action<double>, IDisposable> start) =>
        _start = start ?? throw new ArgumentNullException(nameof(start));

    /// <summary>Delivers elapsed seconds. Zero accepts every available display tick.</summary>
    public IDisposable Subscribe(Action<float> update, int framesPerSecond = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(update);
        ArgumentOutOfRangeException.ThrowIfNegative(framesPerSecond);
        var item = new Subscription(this, update, framesPerSecond);
        _subscriptions.Add(item);
        if (_source is null && !_starting)
        {
            _starting = true;
            try
            {
                int generation = ++_generation;
                var source = _start(stamp => Tick(generation, stamp));
                if (_disposed || _subscriptions.Count == 0) source.Dispose();
                else _source = source;
            }
            catch
            {
                foreach (var entry in _subscriptions) entry.Detach();
                Compact();
                throw;
            }
            finally { _starting = false; }
        }
        return item;
    }

    private void Tick(int generation, double stamp)
    {
        if (_disposed || generation != _generation || _ticking) return;
        _ticking = true;
        try
        {
            int count = _subscriptions.Count;
            for (int i = 0; i < count; i++) _subscriptions[i].Advance(stamp);
        }
        finally
        {
            _ticking = false;
            if (_needsCompaction) Compact();
        }
    }

    private void Compact()
    {
        _needsCompaction = false;
        _subscriptions.RemoveAll(static entry => !entry.Active);
        if (_subscriptions.Count != 0 || _source is not { } source) return;
        _source = null;
        _generation++;
        source.Dispose();
    }

    /// <summary>Removes listeners and stops delivery. May be called from a subscriber.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var subscription in _subscriptions) subscription.Detach();
        if (_ticking) _needsCompaction = true;
        else Compact();
    }

    private sealed class Subscription(UiFrameScheduler owner, Action<float> update, int framesPerSecond) : IDisposable
    {
        private UiDisplayFrameClock _clock;
        private UiFrameScheduler? _owner = owner;
        private Action<float>? _update = update;
        public bool Active => _owner is not null;

        public void Advance(double stamp)
        {
            if (_update is { } callback && _clock.TryAdvance(stamp, framesPerSecond, out float elapsed)) callback(elapsed);
        }

        public void Detach()
        {
            _owner = null;
            _update = null;
        }

        public void Dispose()
        {
            if (_owner is not { } scheduler) return;
            Detach();
            if (scheduler._ticking) scheduler._needsCompaction = true;
            else scheduler.Compact();
        }
    }
}
