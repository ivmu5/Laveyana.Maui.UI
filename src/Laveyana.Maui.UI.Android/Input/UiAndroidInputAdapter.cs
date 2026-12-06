using Android.Views;
using AndroidX.Activity;
using AndroidX.Core.View;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Input;

namespace Laveyana.Maui.UI.Android.Input;

/// <summary>Identifies a predictive Back preview notification.</summary>
public enum UiAndroidBackPhase
{
    /// <summary>The system gesture started.</summary>
    Started,
    /// <summary>The system reported progress.</summary>
    Progressed,
    /// <summary>The system cancelled the gesture.</summary>
    Cancelled,
    /// <summary>The system committed the gesture.</summary>
    Committed,
}

/// <summary>Reports the system Back gesture stage and progress from zero to one.</summary>
public readonly record struct UiAndroidBackPreview(UiAndroidBackPhase Phase, float Progress);

/// <summary>Adapts AndroidX system Back, predictive gestures, and optional hardware events to one window router.</summary>
public sealed class UiAndroidInputAdapter : IDisposable
{
    private readonly ComponentActivity _activity;
    private readonly UiInputRouter _router;
    private readonly UiInputPressTracker _presses;
    private readonly OnBackPressedDispatcher _dispatcher;
    private readonly SystemBackCallback _back;
    private readonly IDisposable _ime;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly CancellationToken _stopping;
    private readonly HashSet<UiInputGesture> _mouseKeys = [];
    private bool _gesture;
    private bool _routingSystemBack;
    private bool _disposed;

    /// <summary>Registers a lifecycle-aware callback on the activity's main thread.</summary>
    public UiAndroidInputAdapter(ComponentActivity activity, UiInputRouter router)
    {
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _router = router ?? throw new ArgumentNullException(nameof(router));
        _stopping = _shutdown.Token;
        _presses = new(router, submit: DispatchAsync);
        _dispatcher = activity.OnBackPressedDispatcher;
        _back = new(this, router.Resolve(UiInputGesture.SystemBack) is not null);
        _dispatcher.AddCallback(activity, _back);
        _ime = router.Register(UiInputLayer.Focus, DismissIme);
    }

    /// <summary>Occurs during Android 14+ system Back previews. Navigation runs when the gesture commits.</summary>
    public event Action<UiAndroidBackPreview>? PredictiveBackChanged;

    /// <summary>Gets the last callback or route error, when present.</summary>
    public UiError? LastError { get; private set; }

    /// <summary>Lets Android own system Back and its animation while interception is disabled.</summary>
    public void SetSystemBackEnabled(bool enabled)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!enabled) EndPreview(UiAndroidBackPhase.Cancelled);
        _back.Enabled = enabled && _router.Resolve(UiInputGesture.SystemBack) is not null;
    }

    /// <summary>Handles supported keys from the activity's DispatchKeyEvent override.</summary>
    public bool ProcessKey(KeyEvent? key)
    {
        if (_disposed || key is null) return false;
        bool mouse = key.IsFromSource(InputSourceType.Mouse);
        if (mouse && key.KeyCode is Keycode.Back or Keycode.Forward)
            return ProcessMouseKey(key, key.KeyCode == Keycode.Back ? UiInputGesture.MouseBack : UiInputGesture.MouseForward);

        var gesture = key.KeyCode switch
        {
            Keycode.DpadLeft => UiInputGesture.AltLeft,
            Keycode.DpadRight => UiInputGesture.AltRight,
            Keycode.Escape => UiInputGesture.Escape,
            _ => (UiInputGesture?)null,
        };
        if (gesture is not { } input) return false;
        if (key.Action == KeyEventActions.Up) return ReleaseKey(input, key.IsCanceled);
        if (key.Action != KeyEventActions.Down || (input != UiInputGesture.Escape && (!key.IsAltPressed || key.IsCtrlPressed)))
            return false;
        return _presses.Press(input, UiInputSource.Keyboard, repeat: key.RepeatCount > 0);
    }

    /// <summary>Handles auxiliary mouse buttons from the activity's DispatchGenericMotionEvent override.</summary>
    public bool ProcessGenericMotion(MotionEvent? motion)
    {
        if (_disposed || motion is null || !motion.IsFromSource(InputSourceType.Mouse)) return false;
        if (motion.ActionMasked is not (MotionEventActions.ButtonPress or MotionEventActions.ButtonRelease)) return false;
        var gesture = motion.ActionButton switch
        {
            MotionEventButtonState.Back => UiInputGesture.MouseBack,
            MotionEventButtonState.Forward => UiInputGesture.MouseForward,
            _ => (UiInputGesture?)null,
        };
        if (gesture is not { } input) return false;
        // Android can report both a synthesized key and the button event for the same physical press.
        if (_mouseKeys.Contains(input)) return true;
        return motion.ActionMasked == MotionEventActions.ButtonPress
            ? _presses.Press(input, UiInputSource.Mouse)
            : _presses.Release(input);
    }

    /// <summary>Cancels pending hardware presses on activity focus loss.</summary>
    public void CancelPendingPresses()
    {
        _presses.CancelAll();
        _mouseKeys.Clear();
    }

    private bool ProcessMouseKey(KeyEvent key, UiInputGesture input)
    {
        if (_router.Resolve(input) is null) return false;
        if (key.Action == KeyEventActions.Down)
        {
            _mouseKeys.Add(input);
            return _presses.Press(input, UiInputSource.Mouse, repeat: key.RepeatCount > 0);
        }
        if (key.Action != KeyEventActions.Up) return false;
        _mouseKeys.Remove(input);
        ReleaseKey(input, key.IsCanceled);
        return true;
    }

    private bool ReleaseKey(UiInputGesture input, bool cancelled) =>
        cancelled ? _presses.Cancel(input) : _presses.Release(input);

    private ValueTask<UiInputOutcome> DismissIme(UiInputRequest input, CancellationToken cancellationToken)
    {
        if (input.Action is not (UiInputAction.Back or UiInputAction.Cancel) || _activity.Window is not { } window)
            return ValueTask.FromResult(default(UiInputOutcome));
        int ime = WindowInsetsCompat.Type.Ime();
        var view = window.DecorView;
        if (ViewCompat.GetRootWindowInsets(view)?.IsVisible(ime) != true) return ValueTask.FromResult(default(UiInputOutcome));
        WindowCompat.GetInsetsController(window, view)?.Hide(ime);
        return ValueTask.FromResult(new UiInputOutcome(UiInputStatus.Handled));
    }

    private async ValueTask DispatchAsync(UiInputRequest input)
    {
        var result = await _router.RouteAsync(input, _stopping).ConfigureAwait(false);
        _activity.RunOnUiThread(() =>
        {
            if (_disposed) return;
            bool systemBack = input.Source is UiInputSource.SystemBack or UiInputSource.PredictiveBack;
            if (systemBack) _routingSystemBack = false;
            if (result.Status == UiInputStatus.Failed) LastError = result.Error;
            if (result.Status == UiInputStatus.NotHandled &&
                (systemBack || input.Action == UiInputAction.Back && input.Gesture != UiInputGesture.Escape)) PassToPlatform();
        });
    }

    private void PassToPlatform()
    {
        if (_activity.IsFinishing || _activity.IsDestroyed) return;
        bool enabled = _back.Enabled;
        _back.Enabled = false;
        try { _dispatcher.OnBackPressed(); }
        catch (Exception failure) { RecordError("input.android.fallback", failure); }
        finally { if (!_disposed) _back.Enabled = enabled; }
    }

    private async void OnSystemBack()
    {
        if (_disposed) return;
        if (_routingSystemBack)
        {
            EndPreview(UiAndroidBackPhase.Cancelled);
            return;
        }
        var source = _gesture ? UiInputSource.PredictiveBack : UiInputSource.SystemBack;
        EndPreview(UiAndroidBackPhase.Committed);
        if (_router.Resolve(UiInputGesture.SystemBack) is not { } action)
        {
            PassToPlatform();
            return;
        }
        _routingSystemBack = true;
        try { await DispatchAsync(new UiInputRequest(action, source) { Gesture = UiInputGesture.SystemBack }); }
        catch (Exception failure)
        {
            _routingSystemBack = false;
            RecordError("input.android.back", failure);
        }
    }

    private void EndPreview(UiAndroidBackPhase phase)
    {
        if (!_gesture) return;
        _gesture = false;
        PublishPreview(phase, phase == UiAndroidBackPhase.Committed ? 1 : 0);
    }

    private void PublishPreview(UiAndroidBackPhase phase, float progress)
    {
        try { PredictiveBackChanged?.Invoke(new(phase, progress)); }
        catch (Exception failure) { RecordError("input.android.preview", failure); }
    }

    private void RecordError(string code, Exception failure) => LastError = new(code, string.IsNullOrWhiteSpace(failure.Message)
        ? "Android input processing failed." : failure.Message);

    /// <summary>Unregisters input handlers and cancels pending work on the activity thread.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        EndPreview(UiAndroidBackPhase.Cancelled);
        PredictiveBackChanged = null;
        _ime.Dispose();
        _presses.Dispose();
        _mouseKeys.Clear();
        _back.Remove();
        _back.Dispose();
        try { _shutdown.Cancel(); }
        finally { _shutdown.Dispose(); }
    }

    private sealed class SystemBackCallback(UiAndroidInputAdapter adapter, bool enabled) : OnBackPressedCallback(enabled)
    {
        public override void HandleOnBackPressed() => adapter.OnSystemBack();

        public override void HandleOnBackStarted(BackEventCompat backEvent)
        {
            adapter._gesture = true;
            adapter.PublishPreview(UiAndroidBackPhase.Started, backEvent.Progress);
        }

        public override void HandleOnBackProgressed(BackEventCompat backEvent)
        {
            if (adapter._gesture) adapter.PublishPreview(UiAndroidBackPhase.Progressed, backEvent.Progress);
        }

        public override void HandleOnBackCancelled() => adapter.EndPreview(UiAndroidBackPhase.Cancelled);
    }
}
