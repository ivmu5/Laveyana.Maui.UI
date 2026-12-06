using System.ComponentModel;
using System.Diagnostics;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Display;
using Laveyana.Maui.UI.Navigation;

namespace Laveyana.Maui.UI.Animation;

/// <summary>Shares a window frame source between visible display activities and finite transitions.</summary>
public sealed class UiAnimationCoordinator : IDisposable
{
    private const string AppearanceChannel = "workspace.appearance";
    private readonly IUiDispatcher _owner;
    private readonly UiFrameScheduler _frames;
    private readonly HashSet<FrameActivity> _activities = [];
    private readonly Dictionary<(VisualElement View, string Channel), Motion> _motions = [];
    private bool _reducedMotion, _disposed;

    /// <summary>Creates a coordinator with a display source that uses monotonic seconds.</summary>
    public UiAnimationCoordinator(IUiDispatcher owner, Func<Action<double>, IDisposable> startFrames, UiMotionSettings? settings = null)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _frames = new(startFrames);
        Settings = settings ?? new();
        Validate(Settings);
        _frames.FrameRateLimit = (int)Settings.FrameRate;
        Visibility.Update(active: true, visible: true);
        Visibility.RenderAvailabilityChanged += OnVisibility;
    }

    /// <summary>Gets the window and display state. Update it on the owning UI thread.</summary>
    public UiVisibilityState Visibility { get; } = new();

    /// <summary>Gets the timing and frame limit for this window.</summary>
    public UiMotionSettings Settings { get; private set; }

    /// <summary>Whether decorative motion settles directly at its target.</summary>
    public bool ReducesMotion => _reducedMotion || !Settings.Enabled;

    /// <summary>Gets the last isolated frame or frame-source error.</summary>
    public UiError? LastFrameError => _frames.LastError;

    /// <summary>Gets the number of failed frame callbacks.</summary>
    public long FailedFrameCallbacks => _frames.FailedCallbacks;

    /// <summary>Gets the number of frame-source failures.</summary>
    public long FrameSourceFailures => _frames.SourceFailures;

    /// <summary>Occurs when finished state replaces motion or motion becomes available again.</summary>
    public event Action<bool>? MotionPreferenceChanged;

    /// <summary>Gets window frame counters on the owning UI thread.</summary>
    public UiFrameUsage GetFrameUsage()
    {
        VerifyAccess();
        return _frames.GetUsage();
    }

    /// <summary>Updates the window frame limit and settings for new transitions.</summary>
    public void Configure(UiMotionSettings settings)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(settings);
        Validate(settings);
        bool previous = ReducesMotion;
        Settings = settings;
        _frames.FrameRateLimit = (int)settings.FrameRate;
        ApplyPreference(previous);
    }

    /// <summary>Updates the operating system or application's reduced-motion preference.</summary>
    public void SetReducedMotion(bool reduced)
    {
        VerifyAccess();
        bool previous = ReducesMotion;
        _reducedMotion = reduced;
        ApplyPreference(previous);
    }

    /// <summary>Tracks a display activity that can be suspended with a page or workspace section.</summary>
    /// <param name="draw">Renders a frame from the shared clock.</param>
    /// <param name="framesPerSecond">Local limit, or zero to use the window limit.</param>
    /// <param name="visible">Whether this activity should start when the window can render.</param>
    public IUiPageVisualActivity TrackFrames(Action<UiRenderFrame> draw, int framesPerSecond = 0, bool visible = true)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentOutOfRangeException.ThrowIfNegative(framesPerSecond);
        var activity = new FrameActivity(this, draw, framesPerSecond);
        _activities.Add(activity);
        try { if (visible) activity.Resume(); }
        catch { activity.Dispose(); throw; }
        return activity;
    }

    /// <summary>Runs a finite transition. A new transition for the same view and channel supersedes the earlier one.</summary>
    /// <remarks>Draw receives eased progress. Cancellation leaves its current value. Hidden or reduced motion settles at the target.</remarks>
    public Task AnimateAsync(VisualElement view, string channel, Action<double> draw, TimeSpan? duration = null,
        Easing? easing = null, int framesPerSecond = 0, CancellationToken cancellationToken = default)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(view);
        ArgumentException.ThrowIfNullOrWhiteSpace(channel);
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentOutOfRangeException.ThrowIfNegative(framesPerSecond);
        cancellationToken.ThrowIfCancellationRequested();
        TimeSpan length = duration ?? TimeSpan.FromMilliseconds(Settings.DefaultDurationMilliseconds);
        ArgumentOutOfRangeException.ThrowIfLessThan(length, TimeSpan.Zero);
        var key = (view, channel);
        if (_motions.TryGetValue(key, out var previous)) End(previous, settle: false);
        if (ReducesMotion || !Visibility.CanRender || !ViewIsVisible(view) || length == TimeSpan.Zero)
        {
            draw(1);
            return Task.CompletedTask;
        }

        var motion = new Motion(this, key, draw, easing ?? Easing.CubicOut, length.TotalSeconds, cancellationToken);
        _motions.Add(key, motion);
        try
        {
            view.Unloaded += motion.OnUnloaded;
            view.PropertyChanged += motion.OnPropertyChanged;
            motion.LinkCancellation(cancellationToken.Register(static state => ((Motion)state!).Cancel(), motion));
            if (!motion.Completion.Task.IsCompleted)
            {
                draw(0);
                if (!motion.Completion.Task.IsCompleted)
                    motion.LinkFrames(_frames.SubscribeFrames(motion.Advance, framesPerSecond));
            }
        }
        catch (Exception failure) { End(motion, settle: false, failure); }
        return motion.Completion.Task;
    }

    internal void AnimateAppearance(VisualElement view)
    {
        StopAppearance(view, settle: true);
        if (_disposed || ReducesMotion || !Visibility.CanRender || !ViewIsVisible(view)) return;
        double opacity = view.Opacity;
        _ = ObserveAppearanceAsync(AnimateAsync(view, AppearanceChannel, value => view.Opacity = opacity * (.82 + .18 * value)));
    }

    internal void StopAppearance(VisualElement view, bool settle)
    {
        if (_motions.TryGetValue((view, AppearanceChannel), out var running)) End(running, settle);
    }

    /// <summary>Settles active transitions and releases the display source and subscriptions.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        VerifyAccess();
        _disposed = true;
        Visibility.RenderAvailabilityChanged -= OnVisibility;
        Settle();
        foreach (var activity in _activities.ToArray()) activity.Dispose();
        MotionPreferenceChanged = null;
        _frames.Dispose();
    }

    private void VerifyAccess()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_owner.IsDispatchRequired) throw new InvalidOperationException("Update animations on their window dispatcher.");
    }

    private static void Validate(UiMotionSettings settings)
    {
        _ = UiFramePolicy.FrameIntervalMilliseconds(settings.FrameRate);
        ArgumentOutOfRangeException.ThrowIfNegative(settings.DefaultDurationMilliseconds);
    }

    private void ApplyPreference(bool previous)
    {
        if (ReducesMotion == previous) return;
        if (ReducesMotion) Settle();
        MotionPreferenceChanged?.Invoke(ReducesMotion);
    }

    private void OnVisibility(bool visible)
    {
        if (!visible) Settle();
        foreach (var activity in _activities.ToArray())
            try { activity.Sync(); }
            catch (Exception failure) { _frames.RecordError("render.activity", failure); }
    }

    private void Settle()
    {
        foreach (var motion in _motions.Values.ToArray()) End(motion, settle: true);
    }

    private void End(Motion motion, bool settle, Exception? failure = null)
    {
        if (!_motions.TryGetValue(motion.Key, out var current) || !ReferenceEquals(current, motion)) return;
        _motions.Remove(motion.Key);
        try
        {
            motion.Release();
            if (failure is not null) motion.Completion.TrySetException(failure);
            else if (!settle || motion.Token.IsCancellationRequested) motion.Completion.TrySetCanceled(motion.Token);
            else
            {
                motion.Draw(1);
                motion.Completion.TrySetResult();
            }
        }
        catch (Exception cleanup) { motion.Completion.TrySetException(cleanup); }
    }

    private static bool ViewIsVisible(VisualElement view)
    {
        for (Element? element = view; element is not null; element = element.Parent)
            if (element is VisualElement { IsVisible: false }) return false;
        return true;
    }

    private static async Task ObserveAppearanceAsync(Task animation)
    {
        try { await animation.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception failure) { Debug.WriteLine(failure); }
    }

    private sealed class FrameActivity(UiAnimationCoordinator owner, Action<UiRenderFrame> draw, int rate) : IUiPageVisualActivity
    {
        private bool _visible, _starting;
        private UiAnimationCoordinator? _owner = owner;
        private Action<UiRenderFrame>? _draw = draw;
        private IDisposable? _subscription;

        public void Resume()
        {
            VerifyAccess();
            _visible = true;
            Sync();
        }

        public void Suspend()
        {
            VerifyAccess();
            _visible = false;
            Sync();
        }

        internal void Sync()
        {
            if (CanRender)
            {
                if (_subscription is not null || _starting) return;
                _starting = true;
                try
                {
                    var subscription = _owner!._frames.SubscribeFrames(Deliver, rate);
                    if (CanRender) _subscription = subscription;
                    else subscription.Dispose();
                }
                finally { _starting = false; }
                return;
            }
            var pending = _subscription;
            _subscription = null;
            pending?.Dispose();
        }

        private bool CanRender => _owner is { _disposed: false } coordinator && _visible && coordinator.Visibility.CanRender;
        private void Deliver(UiRenderFrame frame)
        {
            if (!CanRender) return;
            try { _draw?.Invoke(frame); }
            catch
            {
                // Clear the activity's subscription as well as the scheduler entry.
                // A later explicit Resume can retry after the application repairs the callback.
                _visible = false;
                Sync();
                throw;
            }
        }

        private void VerifyAccess()
        {
            if (_owner?._owner.IsDispatchRequired == true)
                throw new InvalidOperationException("Update frame activities on their window dispatcher.");
        }

        public void Dispose()
        {
            VerifyAccess();
            _owner?._activities.Remove(this);
            _owner = null;
            _draw = null;
            Sync();
        }
    }

    private sealed class Motion(UiAnimationCoordinator owner, (VisualElement View, string Channel) key, Action<double> draw,
        Easing easing, double duration, CancellationToken token)
    {
        private bool _released;
        private double? _initial;
        private CancellationTokenRegistration _registration;
        private IDisposable? _frames;
        internal (VisualElement View, string Channel) Key { get; } = key;
        internal Action<double> Draw { get; } = draw;
        internal CancellationToken Token { get; } = token;
        internal TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void LinkFrames(IDisposable subscription)
        {
            if (_released) subscription.Dispose();
            else _frames = subscription;
        }

        internal void LinkCancellation(CancellationTokenRegistration registration)
        {
            if (_released) registration.Unregister();
            else _registration = registration;
        }

        internal void Advance(UiRenderFrame frame)
        {
            if (_released) return;
            if (Token.IsCancellationRequested || !ViewIsVisible(Key.View))
            {
                owner.End(this, settle: !Token.IsCancellationRequested);
                return;
            }
            _initial ??= frame.Timestamp;
            double progress = (frame.Timestamp - _initial.Value) / duration;
            if (progress >= 1)
            {
                owner.End(this, settle: true);
                return;
            }
            try { Draw(easing.Ease(Math.Max(0, progress))); }
            catch (Exception failure) { owner.End(this, settle: false, failure); }
        }

        internal void OnUnloaded(object? sender, EventArgs args) => owner.End(this, settle: true);

        internal void OnPropertyChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(VisualElement.IsVisible) && !Key.View.IsVisible) owner.End(this, settle: true);
        }

        internal void Cancel()
        {
            if (!owner._owner.IsDispatchRequired) owner.End(this, settle: false);
            else
            {
                try
                {
                    if (!owner._owner.TryDispatch(() => owner.End(this, settle: false))) Completion.TrySetCanceled(Token);
                }
                catch (Exception failure)
                {
                    Debug.WriteLine(failure);
                    Completion.TrySetCanceled(Token);
                }
            }
        }

        internal void Release()
        {
            _released = true;
            Key.View.Unloaded -= OnUnloaded;
            Key.View.PropertyChanged -= OnPropertyChanged;
            _registration.Unregister();
            _frames?.Dispose();
            _frames = null;
        }
    }
}
