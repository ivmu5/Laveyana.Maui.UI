using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.Scheduling;

/// <summary>The current execution state of a job.</summary>
public enum UiJobStatus
{
    /// <summary>The job has been accepted.</summary>
    Queued,
    /// <summary>The job awaits prerequisite jobs.</summary>
    WaitingForDependencies,
    /// <summary>The job awaits executor or resource capacity.</summary>
    WaitingForResources,
    /// <summary>The job can execute its callback.</summary>
    Running,
    /// <summary>The job has reached a pause checkpoint.</summary>
    Paused,
    /// <summary>The job awaits an operation with its permits released.</summary>
    Waiting,
    /// <summary>The job is between retry attempts.</summary>
    WaitingForRetry,
    /// <summary>The job produced a value.</summary>
    Succeeded,
    /// <summary>The job finished with an error.</summary>
    Failed,
    /// <summary>The job finished after cancellation.</summary>
    Cancelled
}

/// <summary>A consistent view of a job's status, current attempt and progress.</summary>
/// <param name="Status">The current state.</param>
/// <param name="Attempt">The current attempt number, or zero before execution.</param>
/// <param name="Progress">The reported progress of the current attempt, between zero and one.</param>
public sealed record UiJobSnapshot(UiJobStatus Status, int Attempt, double? Progress);

/// <summary>Represents a job whose completion can be used as a prerequisite.</summary>
public abstract class UiJobHandle
{
    private readonly UiLifetime _lifetime = new();
    private readonly object _stateGate = new();
    private UiJobSnapshot _snapshot = new(UiJobStatus.Queued, 0, null);
    private TaskCompletionSource? _resume;

    internal UiJobHandle(object owner, UiJobHandle[] dependencies) => (Owner, Dependencies) = (owner, dependencies);

    internal object Owner { get; }
    internal UiJobHandle[] Dependencies { get; set; }
    internal UiJobHandle? WaitingFor { get; set; }
    internal CancellationToken Token => _lifetime.Stopping;
    internal abstract Task Finished { get; }

    /// <summary>Gets the latest job snapshot.</summary>
    public UiJobSnapshot Snapshot => Volatile.Read(ref _snapshot);

    /// <summary>Requests a pause at the next checkpoint.</summary>
    /// <returns>True when a new pause was requested.</returns>
    public bool Pause()
    {
        lock (_stateGate)
        {
            if (Finished.IsCompleted || Token.IsCancellationRequested || _resume is not null) return false;
            _resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return true;
        }
    }

    /// <summary>Lets a paused job continue through its checkpoint.</summary>
    /// <returns>True when a pause request was released.</returns>
    public bool Resume()
    {
        lock (_stateGate)
        {
            if (_resume is not { } resume) return false;
            _resume = null;
            resume.SetResult();
            return true;
        }
    }

    /// <summary>Requests cancellation of the shared job and waits for cancellation callbacks.</summary>
    public ValueTask CancelAsync() => Finished.IsCompleted ? ValueTask.CompletedTask : _lifetime.DisposeAsync();

    internal async ValueTask WaitWhilePausedAsync()
    {
        while (PauseTask is { } paused)
        {
            Shift(UiJobStatus.Paused);
            await paused.WaitAsync(Token).ConfigureAwait(false);
        }
    }

    internal Task? PauseTask
    {
        get { lock (_stateGate) return _resume?.Task; }
    }

    internal void Shift(UiJobStatus status)
    {
        lock (_stateGate) Volatile.Write(ref _snapshot, _snapshot with { Status = status });
    }

    internal void StartAttempt(int attempt)
    {
        lock (_stateGate) Volatile.Write(ref _snapshot, _snapshot with { Attempt = attempt, Progress = null });
    }

    internal void SetProgress(double progress)
    {
        lock (_stateGate) Volatile.Write(ref _snapshot, _snapshot with { Progress = progress });
    }

    internal void SetTerminal(UiJobStatus status)
    {
        lock (_stateGate)
        {
            var resume = _resume;
            _resume = null;
            Volatile.Write(ref _snapshot, _snapshot with { Status = status });
            resume?.SetResult();
        }
    }
}

/// <summary>Represents a job with a typed result.</summary>
/// <typeparam name="TResult">The type of the job's value.</typeparam>
public sealed class UiJobHandle<TResult> : UiJobHandle
{
    private readonly TaskCompletionSource<UiResult<TResult>> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal UiJobHandle(object owner, UiJobHandle[] dependencies) : base(owner, dependencies) { }

    internal override Task Finished => _completion.Task;

    /// <summary>Waits for the job. Cancellation of this wait leaves shared job execution active.</summary>
    /// <exception cref="InvalidOperationException">A running job tries to wait directly. Use its context to wait for another job.</exception>
    public ValueTask<UiResult<TResult>> WaitAsync(CancellationToken cancellationToken = default)
    {
        if (!Finished.IsCompleted && UiJobContext.Current.Value is { IsActive: true })
            throw new InvalidOperationException("Use the running context to wait for a job with its permits released.");
        return new(_completion.Task.WaitAsync(cancellationToken));
    }

    internal Task<UiResult<TResult>> WaitForCompletionAsync(CancellationToken token) => _completion.Task.WaitAsync(token);

    internal void Complete(UiResult<TResult> result)
    {
        SetTerminal(result.Status switch
        {
            UiResultStatus.Succeeded => UiJobStatus.Succeeded,
            UiResultStatus.Failed => UiJobStatus.Failed,
            _ => UiJobStatus.Cancelled
        });
        _completion.SetResult(result);
    }
}
