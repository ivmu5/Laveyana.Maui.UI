namespace Laveyana.Maui.UI.Notifications;

public sealed partial class UiNotificationHost
{
    private readonly Action? _onFrameDemandChanged;
    private readonly Dictionary<(VisualElement View, string Name), Motion> _motions = new();
    private readonly List<Motion> _frameMotions = new();
    private bool _displayFramesPaused, _lastDemand;
    private double? _lastProgressFrame;
    internal bool ReducesMotion { get; private set; }

    /// <summary>Attaches a notification host that uses the application's display clock.</summary>
    /// <param name="host">Grid receiving the notification overlay.</param>
    /// <param name="style">Optional application theme and labels.</param>
    /// <param name="topInset">Optional reserved space above the overlay.</param>
    /// <param name="onFrameDemandChanged">Reevaluates the application's frame subscription.</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> or <paramref name="onFrameDemandChanged"/> is null.</exception>
    public UiNotificationHost(Grid host, UiNotificationStyle? style, Func<double>? topInset, Action onFrameDemandChanged)
        : this(onFrameDemandChanged ?? throw new ArgumentNullException(nameof(onFrameDemandChanged)), host, style, topInset)
    {
    }

    /// <summary>Whether entrance, expansion, exit or progress updates need display ticks.</summary>
    public bool NeedsDisplayFrames => _onFrameDemandChanged is not null && !_disposed && !_suspended && !_displayFramesPaused &&
        (_motions.Count != 0 || !ReducesMotion && _notifications.Any(item => item.NeedsProgressAnimation));

    internal void SetReducedMotion(bool reduced)
    {
        if (ReducesMotion == reduced) return;
        ReducesMotion = reduced;
        if (reduced)
        {
            FinishDisplayMotion();
            _notificationProgressTimer?.Stop();
            foreach (var item in _notifications) item.SettleProgress();
        }
        else if (_notifications.Any(item => item.NeedsProgressAnimation)) EnsureNotificationProgressTimer();
        SyncFrameDemand();
    }

    /// <summary>Advances the notification motions on the owning UI thread.</summary>
    public void AdvanceDisplayFrame(double time)
    {
        if (!NeedsDisplayFrames || !double.IsFinite(time)) return;
        _frameMotions.Clear();
        _frameMotions.AddRange(_motions.Values);
        foreach (var motion in _frameMotions)
        {
            if (!_motions.TryGetValue(motion.Key, out var current) || !ReferenceEquals(motion, current)) continue;
            motion.Start ??= time;
            double progress = Math.Clamp((time - motion.Start.Value) / motion.Duration, 0, 1);
            motion.Update(motion.Easing.Ease(progress));
            if (progress >= 1 && _motions.TryGetValue(motion.Key, out current) && ReferenceEquals(motion, current))
            {
                _motions.Remove(motion.Key);
                motion.Finished();
            }
        }
        _frameMotions.Clear();
        if (!ReducesMotion && (_lastProgressFrame is not { } last || time < last ||
            time - last >= 1d / Style.Policy.ProgressFramesPerSecond - 1e-9))
        {
            _lastProgressFrame = time;
            DrawProgress();
        }
        SyncFrameDemand();
    }

    /// <summary>Finishes active motion when the application pauses display work.</summary>
    public void PauseDisplayFrames(bool paused)
    {
        if (_onFrameDemandChanged is null || _displayFramesPaused == paused) return;
        _displayFramesPaused = paused;
        RefreshPresentationAvailability();
    }

    internal void AnimateMotion(VisualElement owner, string name, uint duration, Easing easing,
        Action<double> update, Action finished)
    {
        if (ReducesMotion || _suspended || _displayFramesPaused || duration == 0)
        {
            update(1);
            finished();
            return;
        }
        if (_onFrameDemandChanged is null)
        {
            var animation = new Microsoft.Maui.Controls.Animation(update);
            animation.Commit(owner, name, 16, duration, easing, (_, _) => finished());
            return;
        }
        var key = (owner, name);
        _motions[key] = new(key, duration / 1000d, easing, update, finished);
        update(0);
        SyncFrameDemand();
    }

    internal void AbortMotion(VisualElement owner, string name)
    {
        if (_onFrameDemandChanged is null) owner.AbortAnimation(name);
        else if (_motions.Remove((owner, name))) SyncFrameDemand();
    }

    private void FinishDisplayMotion()
    {
        if (_motions.Count == 0) return;
        var active = _motions.Values.ToArray();
        _motions.Clear();
        foreach (var motion in active)
        {
            motion.Update(1);
            motion.Finished();
        }
    }

    private void SyncFrameDemand()
    {
        bool needsFrames = NeedsDisplayFrames;
        if (_lastDemand == needsFrames) return;
        _lastDemand = needsFrames;
        _onFrameDemandChanged?.Invoke();
    }

    private sealed record Motion((VisualElement View, string Name) Key, double Duration, Easing Easing,
        Action<double> Update, Action Finished)
    {
        public double? Start { get; set; }
    }
}
