using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.Animation;

/// <summary>Contains a display timestamp and the time since this subscriber last drew a frame.</summary>
/// <param name="Timestamp">Monotonic seconds from the display source.</param>
/// <param name="Elapsed">Elapsed seconds capped for rendering after a stall.</param>
public readonly record struct UiRenderFrame(double Timestamp, float Elapsed);

/// <summary>Counts display delivery for the scheduler's lifetime.</summary>
/// <param name="SourceTicks">The number of active source callbacks.</param>
/// <param name="WindowFrames">The number accepted by the window clock.</param>
/// <param name="SubscriberCallbacks">The number of rendering callbacks issued after local limits.</param>
public readonly record struct UiFrameUsage(long SourceTicks, long WindowFrames, long SubscriberCallbacks);

/// <summary>Shares a display source among components owned by one UI thread or window.</summary>
/// <remarks>Call this API and deliver source ticks on the owning UI thread.</remarks>
public sealed class UiFrameScheduler : IDisposable
{
    private readonly Func<Action<double>, IDisposable> _start;
    private readonly List<Subscription> _subscriptions = new();
    private IDisposable? _source;
    private UiDisplayFrameClock _windowClock;
    private bool _starting, _ticking, _disposed, _needsCompaction;
    private int _generation;
    private int _frameRateLimit;
    private long _sourceTicks, _windowFrames, _subscriberCallbacks;

    /// <summary>Gets the number of frame callbacks disabled after throwing.</summary>
    public long FailedCallbacks { get; private set; }

    /// <summary>Gets the number of frame-source startup and shutdown failures.</summary>
    public long SourceFailures { get; private set; }

    /// <summary>Gets the most recent rendering or source failure without retaining the failing callback.</summary>
    public UiError? LastError { get; private set; }

    /// <summary>Creates a scheduler with a source that starts on the first subscription.</summary>
    /// <param name="start">Starts delivery of monotonic seconds and returns the source lifetime.</param>
    public UiFrameScheduler(Func<Action<double>, IDisposable> start) =>
        _start = start ?? throw new ArgumentNullException(nameof(start));

    /// <summary>Limits frame delivery to every subscriber. Zero uses each subscriber's own limit.</summary>
    public int FrameRateLimit
    {
        get => _frameRateLimit;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _frameRateLimit = value;
        }
    }

    /// <summary>Gets frame delivery counters on the owning UI thread.</summary>
    public UiFrameUsage GetUsage() => new(_sourceTicks, _windowFrames, _subscriberCallbacks);

    /// <summary>Delivers elapsed seconds. Zero accepts every available display tick.</summary>
    public IDisposable Subscribe(Action<float> update, int framesPerSecond = 0)
    {
        ArgumentNullException.ThrowIfNull(update);
        return SubscribeFrames(frame => update(frame.Elapsed), framesPerSecond);
    }

    /// <summary>Delivers the source timestamp and elapsed seconds under the global and local limits.</summary>
    public IDisposable SubscribeFrames(Action<UiRenderFrame> update, int framesPerSecond = 0)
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
                _windowClock = default;
                var source = _start(stamp => Tick(generation, stamp));
                if (_disposed || _subscriptions.Count == 0)
                {
                    _generation++;
                    StopSource(source);
                }
                else _source = source;
            }
            catch (Exception failure)
            {
                _generation++;
                SourceFailures++;
                RecordError("render.source.start", failure);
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
        _sourceTicks++;
        if (!_windowClock.TryAdvance(stamp, _frameRateLimit, out _)) return;
        _windowFrames++;
        _ticking = true;
        try
        {
            int count = _subscriptions.Count;
            for (int i = 0; i < count; i++)
            {
                var subscription = _subscriptions[i];
                try
                {
                    if (subscription.Advance(stamp, _frameRateLimit)) _subscriberCallbacks++;
                }
                catch (Exception failure)
                {
                    // Quarantine the failing callback, but deliver the frame to other live subscribers.
                    _subscriberCallbacks++;
                    FailedCallbacks++;
                    subscription.Detach();
                    _needsCompaction = true;
                    RecordError("render.callback", failure);
                }
            }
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
        StopSource(source);
    }

    private void StopSource(IDisposable source)
    {
        try { source.Dispose(); }
        catch (Exception failure)
        {
            SourceFailures++;
            RecordError("render.source.stop", failure);
        }
    }

    internal void RecordError(string code, Exception failure) =>
        LastError = new(code, string.IsNullOrWhiteSpace(failure.Message) ? "Rendering failed." : failure.Message);

    /// <summary>Removes listeners and stops delivery. May be called from a subscriber.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var subscription in _subscriptions) subscription.Detach();
        if (_ticking) _needsCompaction = true;
        else Compact();
    }

    private sealed class Subscription(UiFrameScheduler owner, Action<UiRenderFrame> update, int framesPerSecond) : IDisposable
    {
        private UiDisplayFrameClock _clock;
        private UiFrameScheduler? _owner = owner;
        private Action<UiRenderFrame>? _update = update;
        public bool Active => _owner is not null;

        public bool Advance(double stamp, int globalLimit)
        {
            if (_update is not { } callback) return false;
            int limit = globalLimit > 0 && framesPerSecond >= globalLimit ? 0 : framesPerSecond;
            if (!_clock.TryAdvance(stamp, limit, out float elapsed)) return false;
            callback(new(stamp, elapsed));
            return true;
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
