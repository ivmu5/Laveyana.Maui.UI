namespace Laveyana.Maui.UI.Core;

/// <summary>Runs awaitable work on a dispatcher.</summary>
public static class UiDispatcherExtensions
{
    /// <summary>Runs a synchronous callback on the owning UI context and awaits its completion.</summary>
    /// <param name="dispatcher">The dispatcher of the UI being updated.</param>
    /// <param name="callback">The callback to run.</param>
    /// <param name="cancellationToken">A token that cancels work before the callback starts.</param>
    /// <remarks>An executing callback runs to completion. The caller's ExecutionContext flows to the dispatched action unless flow is suppressed. Use the owning scope's stopping token for work that ends with the scope.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="dispatcher"/> or <paramref name="callback"/> is null.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before the callback started.</exception>
    /// <exception cref="InvalidOperationException">The dispatcher rejected the callback.</exception>
    public static async ValueTask InvokeAsync(this IUiDispatcher dispatcher, Action callback, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(callback);
        cancellationToken.ThrowIfCancellationRequested();

        if (!dispatcher.IsDispatchRequired)
        {
            cancellationToken.ThrowIfCancellationRequested();
            callback();
            return;
        }

        // Native dispatchers need not flow ExecutionContext. Preserve logical callback guards
        // (including navigation and job execution) for the action, without changing UI affinity.
        if (ExecutionContext.Capture() is { } context)
        {
            var original = callback;
            callback = () => ExecutionContext.Run(context, static state => ((Action)state!).Invoke(), original);
        }
        var work = new PendingDispatch(callback, cancellationToken);
        using var registration = cancellationToken.UnsafeRegister(static state => ((PendingDispatch)state!).Cancel(), work);
        if (!work.Completion.IsCompleted)
        {
            try
            {
                if (!dispatcher.TryDispatch(work.Run))
                    work.Reject(new InvalidOperationException("The UI dispatcher rejected the callback."));
            }
            catch (Exception failure)
            {
                work.Reject(failure);
            }
        }

        await work.Completion.ConfigureAwait(false);
    }

    private sealed class PendingDispatch(Action callback, CancellationToken cancellationToken)
    {
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Action? _callback = callback;

        public Task Completion => _completion.Task;

        public void Run()
        {
            Action? action = TakeCallback();
            if (action is null) return;

            if (cancellationToken.IsCancellationRequested)
            {
                _completion.SetCanceled(cancellationToken);
                return;
            }

            try
            {
                action();
                _completion.SetResult();
            }
            catch (Exception failure)
            {
                _completion.SetException(failure);
            }
        }

        public void Cancel()
        {
            if (TakeCallback() is not null) _completion.SetCanceled(cancellationToken);
        }

        public void Reject(Exception failure)
        {
            if (TakeCallback() is null) return;
            if (cancellationToken.IsCancellationRequested) _completion.SetCanceled(cancellationToken);
            else _completion.SetException(failure);
        }

        // Taking the callback selects one outcome and releases its captured state on cancellation.
        private Action? TakeCallback() => Interlocked.Exchange(ref _callback, null);
    }
}
