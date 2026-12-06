using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Resources;

namespace Laveyana.Maui.UI.Scheduling;

/// <summary>Provides cooperative control and permit ownership during one job attempt.</summary>
public sealed class UiJobContext
{
    internal static readonly AsyncLocal<UiJobContext?> Current = new();
    private readonly UiJobScheduler _scheduler;
    private readonly UiJobHandle _job;
    private readonly UiJobOptions _options;
    private UiResourceLease? _lease;
    private bool _serialHeld;
    private bool _active;
    private int _suspended;

    internal UiJobContext(UiJobScheduler scheduler, UiJobHandle job, UiJobOptions options) =>
        (_scheduler, _job, _options) = (scheduler, job, options);

    internal bool IsActive => Volatile.Read(ref _active);

    /// <summary>Gets the token that signals that this job is stopping.</summary>
    public CancellationToken Stopping => _job.Token;

    /// <summary>Gets the permits for the current phase of work.</summary>
    public UiResourceAmounts Granted => _lease?.Granted ?? default;

    /// <summary>Publishes progress from zero to one for this attempt.</summary>
    public void ReportProgress(double progress)
    {
        EnsureActive();
        if (!double.IsFinite(progress) || progress < 0 || progress > 1)
            throw new ArgumentOutOfRangeException(nameof(progress));
        _job.SetProgress(progress);
    }

    /// <summary>Checks cancellation and honours pause requests, releasing permits while paused.</summary>
    public async ValueTask CheckpointAsync()
    {
        EnsureActive();
        Stopping.ThrowIfCancellationRequested();
        if (_job.PauseTask is null) return;
        await AwaitWithoutResourcesAsync(static _ => ValueTask.FromResult(0)).ConfigureAwait(false);
    }

    /// <summary>Awaits an operation that needs none of this job's permits, then reacquires them.</summary>
    /// <param name="operation">An operation that uses no resources held by the current phase.</param>
    /// <remarks>Each callback owns one context. Await each context operation before starting another.</remarks>
    public async ValueTask<T> AwaitWithoutResourcesAsync<T>(Func<CancellationToken, ValueTask<T>> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        EnsureActive();
        Stopping.ThrowIfCancellationRequested();
        if (Interlocked.CompareExchange(ref _suspended, 1, 0) != 0)
            throw new InvalidOperationException("The job is already waiting without its permits.");

        try
        {
            Release();
            _job.Shift(UiJobStatus.Waiting);
            try { return await operation(Stopping).ConfigureAwait(false); }
            finally
            {
                if (!Stopping.IsCancellationRequested) await AcquireAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            Volatile.Write(ref _suspended, 0);
        }
    }

    /// <summary>Awaits another job with this job's permits released and checks for dependency cycles.</summary>
    public async ValueTask<UiResult<T>> WaitForJobAsync<T>(UiJobHandle<T> job)
    {
        ArgumentNullException.ThrowIfNull(job);
        EnsureActive();
        if (!_scheduler.BeginWait(_job, job)) return await job.WaitForCompletionAsync(Stopping).ConfigureAwait(false);

        try
        {
            return await AwaitWithoutResourcesAsync(token => new ValueTask<UiResult<T>>(job.WaitForCompletionAsync(token)))
                .ConfigureAwait(false);
        }
        finally
        {
            _scheduler.EndWait(_job, job);
        }
    }

    internal async ValueTask AcquireAsync()
    {
        while (true)
        {
            Stopping.ThrowIfCancellationRequested();
            await _job.WaitWhilePausedAsync().ConfigureAwait(false);
            _job.Shift(UiJobStatus.WaitingForResources);
            if (_options.Execution == UiJobExecution.Serial)
            {
                await _scheduler.EnterSerialAsync(Stopping).ConfigureAwait(false);
                _serialHeld = true;
            }

            try { _lease = await _scheduler.AcquireResourcesAsync(_options.Request, Stopping).ConfigureAwait(false); }
            catch
            {
                Release();
                throw;
            }

            if (_job.PauseTask is null)
            {
                _job.Shift(UiJobStatus.Running);
                return;
            }
            Release();
        }
    }

    internal async ValueTask<T> InvokeAsync<T>(Func<UiJobContext, ValueTask<T>> operation)
    {
        var previous = Current.Value;
        Current.Value = this;
        Volatile.Write(ref _active, true);
        try
        {
            Stopping.ThrowIfCancellationRequested();
            return await operation(this).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _active, false);
            Current.Value = previous;
        }
    }

    internal void Release()
    {
        var lease = _lease;
        _lease = null;
        try { lease?.Dispose(); }
        finally
        {
            if (_serialHeld)
            {
                _serialHeld = false;
                _scheduler.ExitSerial();
            }
        }
    }

    private void EnsureActive()
    {
        if (!IsActive || !ReferenceEquals(Current.Value, this))
            throw new InvalidOperationException("The job context is only available to its running callback.");
    }
}
