using Android.Views;

namespace Laveyana.Maui.UI.Android.Display;

/// <summary>Runs one Choreographer callback while this subscription is active. Use it from the UI thread.</summary>
public sealed class UiAndroidFrameLoop : IDisposable
{
    private readonly Choreographer _choreographer;
    private readonly FrameCallback _callback;
    private Action<double>? _draw;
    private bool _insideFrame;

    private UiAndroidFrameLoop(Choreographer choreographer, Action<double> draw)
    {
        _choreographer = choreographer;
        _draw = draw;
        _callback = new FrameCallback(this);
        choreographer.PostFrameCallback(_callback);
    }

    /// <summary>Starts the loop, passing the Android display timestamp in seconds to the callback.</summary>
    public static UiAndroidFrameLoop? Start(Action<double> draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        return Choreographer.Instance is { } choreographer ? new(choreographer, draw) : null;
    }

    /// <summary>Reads the current system preference for animations on Android API 26 and newer.</summary>
    public static bool SystemAnimationsEnabled => !OperatingSystem.IsAndroidVersionAtLeast(26) || global::Android.Animation.ValueAnimator.AreAnimatorsEnabled();

    private void Tick(long timestamp)
    {
        if (_draw is not { } draw) return;
        _insideFrame = true;
        try { draw(timestamp / 1_000_000_000d); }
        finally
        {
            _insideFrame = false;
            if (_draw is null) _callback.Dispose();
            else _choreographer.PostFrameCallback(_callback);
        }
    }

    /// <summary>Detaches the pending callback. Safe to invoke from inside the callback.</summary>
    public void Dispose()
    {
        if (_draw is null) return;
        _draw = null;
        _choreographer.RemoveFrameCallback(_callback);
        if (!_insideFrame) _callback.Dispose();
    }

    private sealed class FrameCallback(UiAndroidFrameLoop owner) : Java.Lang.Object, Choreographer.IFrameCallback
    {
        public void DoFrame(long frameTimeNanos) => owner.Tick(frameTimeNanos);
    }
}
