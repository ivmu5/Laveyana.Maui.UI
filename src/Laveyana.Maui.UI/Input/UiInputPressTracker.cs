using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.Input;

/// <summary>Associates physical input down and up events with one command per press.</summary>
public sealed class UiInputPressTracker : IDisposable
{
    private readonly UiInputRouter _router;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _hold;
    private readonly Func<UiInputRequest, ValueTask> _submit;
    private readonly Dictionary<UiInputGesture, HeldGesture> _pending = [];
    private readonly CancellationTokenSource _shutdown = new();
    private readonly CancellationToken _stopping;
    private bool _disposed;

    /// <summary>Creates a press tracker on the router's owner. Back becomes Home after the hold delay.</summary>
    public UiInputPressTracker(UiInputRouter router, TimeProvider? clock = null, TimeSpan? hold = null,
        Func<UiInputRequest, ValueTask>? submit = null)
    {
        _router = router ?? throw new ArgumentNullException(nameof(router));
        _clock = clock ?? TimeProvider.System;
        _hold = hold ?? TimeSpan.FromMilliseconds(600);
        if (_hold <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(hold));
        _submit = submit ?? RouteAsync;
        _stopping = _shutdown.Token;
        VerifyAccess();
    }

    /// <summary>Gets the last dispatcher or submission error observed by the tracker.</summary>
    public UiError? LastError { get; private set; }

    /// <summary>Records a recognized down event. Repeats consume the event without starting a new command.</summary>
    public bool Press(UiInputGesture gesture, UiInputSource source, bool repeat = false)
    {
        VerifyAccess();
        if (_disposed) return false;
        if (_pending.ContainsKey(gesture)) return true;
        if (_router.Resolve(gesture) is not { } action) return false;
        if (repeat) return true;

        var held = new HeldGesture(gesture, new UiInputRequest(action, source) { Gesture = gesture }, _clock.GetTimestamp());
        _pending.Add(gesture, held);
        if (action == UiInputAction.Back && gesture != UiInputGesture.Escape &&
            source is UiInputSource.Mouse or UiInputSource.Keyboard or UiInputSource.Control)
        {
            held.CanHold = true;
            held.Timer = _clock.CreateTimer(_ => _ = CompleteHoldAsync(held), null, _hold, Timeout.InfiniteTimeSpan);
        }
        return true;
    }

    /// <summary>Completes a recognized press. A consumed hold emits no second command.</summary>
    public bool Release(UiInputGesture gesture)
    {
        VerifyAccess();
        if (!_pending.Remove(gesture, out var held)) return false;
        held.Timer?.Dispose();
        if (!held.Consumed)
        {
            var input = held.CanHold && _clock.GetElapsedTime(held.Started) >= _hold
                ? held.Input with { Action = UiInputAction.Home } : held.Input;
            _ = SubmitAsync(input);
        }
        return true;
    }

    /// <summary>Cancels a press whose release is no longer valid.</summary>
    public bool Cancel(UiInputGesture gesture)
    {
        VerifyAccess();
        if (!_pending.Remove(gesture, out var held)) return false;
        held.Timer?.Dispose();
        return true;
    }

    /// <summary>Clears pending presses when the owner loses focus.</summary>
    public void CancelAll()
    {
        VerifyAccess();
        foreach (var held in _pending.Values) held.Timer?.Dispose();
        _pending.Clear();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        CancelAll();
        try { _shutdown.Cancel(); }
        finally { _shutdown.Dispose(); }
    }

    private async Task CompleteHoldAsync(HeldGesture held)
    {
        try
        {
            await _router.Owner.InvokeAsync(() =>
            {
                if (!_pending.TryGetValue(held.Gesture, out var pending) || !ReferenceEquals(held, pending) || held.Consumed) return;
                held.Consumed = true;
                _ = SubmitAsync(held.Input with { Action = UiInputAction.Home });
            }).ConfigureAwait(false);
        }
        catch (Exception failure) { RecordError(failure); }
    }

    private async Task SubmitAsync(UiInputRequest input)
    {
        try { await _submit(input).ConfigureAwait(false); }
        catch (Exception failure) { RecordError(failure); }
    }

    private async ValueTask RouteAsync(UiInputRequest input)
    {
        var result = await _router.RouteAsync(input, _stopping).ConfigureAwait(false);
        if (result.Status == UiInputStatus.Failed) LastError = result.Error;
    }

    private void VerifyAccess()
    {
        if (_router.Owner.IsDispatchRequired) throw new InvalidOperationException("Track input presses on the owning context.");
    }

    private void RecordError(Exception failure) => LastError = new("input.press", string.IsNullOrWhiteSpace(failure.Message)
        ? "The input press failed." : failure.Message);

    private sealed class HeldGesture(UiInputGesture gesture, UiInputRequest input, long started)
    {
        internal UiInputGesture Gesture { get; } = gesture;
        internal UiInputRequest Input { get; } = input;
        internal long Started { get; } = started;
        internal ITimer? Timer;
        internal bool CanHold;
        internal bool Consumed;
    }
}
