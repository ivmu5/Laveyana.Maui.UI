using System.Diagnostics.Tracing;
using Laveyana.Maui.UI.Core;
using Laveyana.Maui.UI.Resources;

namespace Laveyana.Maui.UI.Scheduling;

/// <summary>Counts scheduler work by current queue and execution state.</summary>
/// <param name="Waiting">Unfinished jobs waiting to execute or reacquire permits.</param>
/// <param name="Running">Jobs executing their callbacks.</param>
/// <param name="Paused">Jobs at a pause checkpoint.</param>
/// <param name="Capacity">The admission limit for unfinished jobs.</param>
public readonly record struct UiJobUsage(int Waiting, int Running, int Paused, int Capacity);

/// <summary>Schedules bounded, cooperative jobs in one application scope.</summary>
public sealed class UiJobScheduler : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly object _owner = new();
    private readonly UiResourceCoordinator _resources;
    private readonly TimeProvider _clock;
    private readonly UiDiagnostics? _diagnostics;
    private readonly int _capacity;
    private readonly SemaphoreSlim _serial = new(1, 1);
    private readonly HashSet<UiJobGroup> _groups = new();
    private readonly Dictionary<(UiJobGroup Group, object Key), Flight> _flights = new();
    private int _active;
    private Task? _shutdown;

    /// <summary>Creates a scheduler using the application's shared resource coordinator.</summary>
    /// <param name="resources">The coordinator that manages job permits.</param>
    /// <param name="capacity">The maximum number of unfinished jobs, including those waiting.</param>
    /// <param name="clock">An optional clock for retry delays.</param>
    /// <param name="diagnostics">An optional event emitter.</param>
    public UiJobScheduler(UiResourceCoordinator resources, int capacity = 256, TimeProvider? clock = null,
        UiDiagnostics? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _resources = resources;
        _clock = clock ?? TimeProvider.System;
        _diagnostics = diagnostics;
        _capacity = capacity;
    }

    /// <summary>Creates a job group whose leases are charged to the supplied resource group.</summary>
    public UiJobGroup CreateGroup(UiKey<UiResourceGroup> resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_shutdown is not null, this);
            var group = new UiJobGroup(this, resources);
            _groups.Add(group);
            return group;
        }
    }

    /// <summary>Samples the current number of jobs in each scheduler state.</summary>
    public UiJobUsage GetUsage()
    {
        lock (_gate)
        {
            int running = 0, paused = 0;
            foreach (var group in _groups)
            {
                foreach (var job in group.Live)
                {
                    var status = job.Snapshot.Status;
                    if (status == UiJobStatus.Running) running++;
                    else if (status == UiJobStatus.Paused) paused++;
                }
            }
            return new(_active - running - paused, running, paused, _capacity);
        }
    }

    internal UiJobHandle<TResult> Submit<TResult>(UiJobGroup group, UiJobOptions options, Func<UiJobContext, ValueTask<TResult>> operation,
        UiKey<TResult>? singleFlight, IEnumerable<UiJobHandle>? dependencies)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(operation);
        options.Validate();
        if (options.Request.Group != group.Resources)
            throw new ArgumentException("Job resources must use the owning group's key.", nameof(options));
        var prerequisites = dependencies?.Distinct().ToArray() ?? [];
        if (prerequisites.Any(job => job is null || !ReferenceEquals(job.Owner, _owner)))
            throw new ArgumentException("Dependencies must be jobs previously submitted to this scheduler.", nameof(dependencies));

        UiJobHandle<TResult> handle;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_shutdown is not null, this);
            ObjectDisposedException.ThrowIf(group.Shutdown is not null, group);
            if (singleFlight is not null && _flights.TryGetValue((group, singleFlight), out var active))
            {
                if (active.Options != options || !active.Handle.Dependencies.SequenceEqual(prerequisites))
                    throw new InvalidOperationException("The job key is already associated with incompatible work.");
                return (UiJobHandle<TResult>)active.Handle;
            }
            if (_active >= _capacity) throw new InvalidOperationException("The job scheduler is full.");

            handle = new(_owner, prerequisites, options.Request.Priority);
            group.Live.Add(handle);
            _active++;
            if (singleFlight is not null) _flights.Add((group, singleFlight), new(handle, options));
        }

        _ = Task.Run(() => RunAsync(group, handle, options, operation, singleFlight));
        return handle;
    }

    internal Task EnterSerialAsync(CancellationToken token) => _serial.WaitAsync(token);

    internal void ExitSerial() => _serial.Release();

    /// <summary>Changes the priority of a job owned by this scheduler.</summary>
    /// <remarks>Queued requests are reordered immediately; running jobs adopt the new priority at their next checkpoint.</remarks>
    public void SetPriority(UiJobHandle job, UiResourcePriority priority)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!Enum.IsDefined(priority)) throw new ArgumentOutOfRangeException(nameof(priority));
        if (!ReferenceEquals(job.Owner, _owner)) throw new ArgumentException("The job belongs to another scheduler.", nameof(job));
        if (job.Finished.IsCompleted) throw new InvalidOperationException("The job is already finished.");
        _resources.ChangePriority(job.PriorityControl, priority);
    }

    internal ValueTask<UiResourceLease> AcquireResourcesAsync(UiResourceRequest request, CancellationToken token,
        UiResourcePriorityControl priority) => _resources.AcquireAsync(request, token, priority);

    internal bool BeginWait(UiJobHandle current, UiJobHandle target)
    {
        if (!ReferenceEquals(target.Owner, _owner)) throw new ArgumentException("The job belongs to another scheduler.", nameof(target));
        lock (_gate)
        {
            if (target.Finished.IsCompleted) return false;
            if (current.WaitingFor is not null || Reaches(target, current))
                throw new InvalidOperationException("This wait would create a dependency cycle or a second outstanding wait.");
            current.WaitingFor = target;
            return true;
        }
    }

    internal void EndWait(UiJobHandle current, UiJobHandle target)
    {
        lock (_gate)
        {
            if (ReferenceEquals(current.WaitingFor, target)) current.WaitingFor = null;
        }
    }

    private static bool Reaches(UiJobHandle from, UiJobHandle target)
    {
        var visited = new HashSet<UiJobHandle>();
        var remaining = new Stack<UiJobHandle>();
        remaining.Push(from);
        while (remaining.TryPop(out var job))
        {
            if (ReferenceEquals(job, target)) return true;
            if (job.Finished.IsCompleted || !visited.Add(job)) continue;
            foreach (var dependency in job.Dependencies) remaining.Push(dependency);
            if (job.WaitingFor is { } waiting) remaining.Push(waiting);
        }
        return false;
    }

    private async Task RunAsync<T>(UiJobGroup group, UiJobHandle<T> handle, UiJobOptions options,
        Func<UiJobContext, ValueTask<T>> operation, UiKey<T>? singleFlight)
    {
        var previous = UiJobHandle.CurrentExecution.Value;
        UiJobHandle.CurrentExecution.Value = handle;
        try { await RunJobAsync(group, handle, options, operation, singleFlight).ConfigureAwait(false); }
        finally { UiJobHandle.CurrentExecution.Value = previous; }
    }

    private async Task RunJobAsync<T>(UiJobGroup group, UiJobHandle<T> handle, UiJobOptions options,
        Func<UiJobContext, ValueTask<T>> operation, UiKey<T>? singleFlight)
    {
        UiResult<T> result;
        try { result = await ExecuteAsync(handle, options, operation).ConfigureAwait(false); }
        catch (OperationCanceledException) when (handle.Token.IsCancellationRequested)
        {
            result = UiResult<T>.Cancelled();
        }
        catch (Exception failure)
        {
            result = UiResult<T>.Failure(new("job.failed", FailureMessage(failure)));
        }

        try { await handle.CancelCoreAsync().ConfigureAwait(false); }
        catch (Exception cleanup)
        {
            _diagnostics?.TryWrite("scheduling", "job.cleanup.failed", EventLevel.Warning);
            if (result.Status == UiResultStatus.Succeeded)
                result = UiResult<T>.Failure(new("job.cleanup", FailureMessage(cleanup)));
        }

        lock (_gate)
        {
            group.Live.Remove(handle);
            _active--;
            if (singleFlight is not null) _flights.Remove((group, singleFlight));
            handle.Dependencies = [];
            handle.Complete(result);
        }
    }

    private async Task<UiResult<T>> ExecuteAsync<T>(UiJobHandle handle, UiJobOptions options, Func<UiJobContext, ValueTask<T>> operation)
    {
        var token = handle.Token;
        token.ThrowIfCancellationRequested();
        if (handle.Dependencies.Length != 0)
        {
            handle.Shift(UiJobStatus.WaitingForDependencies);
            foreach (var dependency in handle.Dependencies)
            {
                await dependency.Finished.WaitAsync(token).ConfigureAwait(false);
                if (dependency.Snapshot.Status == UiJobStatus.Cancelled) return UiResult<T>.Cancelled();
                if (dependency.Snapshot.Status != UiJobStatus.Succeeded)
                    return UiResult<T>.Failure(new("job.dependency", "A prerequisite job failed."));
            }
        }

        for (int attempt = 1; ; attempt++)
        {
            var context = new UiJobContext(this, handle, options);
            handle.StartAttempt(attempt);
            await context.AcquireAsync().ConfigureAwait(false);
            Exception failure;
            try
            {
                T value = await context.InvokeAsync(operation).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return UiResult<T>.Success(value);
            }
            catch (Exception error) { failure = error; }
            finally { context.Release(); }

            token.ThrowIfCancellationRequested();
            if (options.Retry is not { } retry || attempt >= retry.MaximumAttempts || !retry.ShouldRetry(failure))
                return UiResult<T>.Failure(new("job.failed", FailureMessage(failure)));

            handle.Shift(UiJobStatus.WaitingForRetry);
            await Task.Delay(retry.Delay, _clock, token).ConfigureAwait(false);
        }
    }

    internal ValueTask CloseGroupAsync(UiJobGroup group)
    {
        UiJobHandle.VerifyExternalJoin("A running job cannot join group shutdown. Use RequestStop.");
        return BeginGroupShutdown(group);
    }

    internal void RequestGroupStop(UiJobGroup group) =>
        UiJobHandle.ObserveFailure(BeginGroupShutdown(group).AsTask());

    private ValueTask BeginGroupShutdown(UiJobGroup group)
    {
        TaskCompletionSource completion;
        UiJobHandle[] live;
        lock (_gate)
        {
            if (group.Shutdown is { } shutdown) return new ValueTask(shutdown);
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            group.Shutdown = completion.Task;
            live = group.Live.ToArray();
        }
        _ = CloseGroupCoreAsync(group, live, completion);
        return new ValueTask(completion.Task);
    }

    private async Task CloseGroupCoreAsync(UiJobGroup group, UiJobHandle[] live, TaskCompletionSource completion)
    {
        var cancellation = Task.WhenAll(live.Select(static job => job.CancelCoreAsync().AsTask()));
        try { await cancellation.ConfigureAwait(false); }
        catch (Exception)
        {
            _diagnostics?.TryWrite("scheduling", "group.cancel.failed", EventLevel.Warning);
        }

        await Task.WhenAll(live.Select(static job => job.Finished)).ConfigureAwait(false);
        lock (_gate)
        {
            _groups.Remove(group);
            if (cancellation.Exception is { } error) completion.SetException(error.Flatten());
            else completion.SetResult();
        }
    }

    /// <summary>Closes admission and requests cancellation of all groups without joining their work.</summary>
    /// <remarks>May be called by a running job. An external owner should subsequently await disposal.</remarks>
    public void RequestStop() => UiJobHandle.ObserveFailure(BeginShutdown().AsTask());

    /// <summary>Closes admission and waits for every group and active job to finish.</summary>
    /// <exception cref="InvalidOperationException">Called from an unfinished job. Use <see cref="RequestStop"/>.</exception>
    public ValueTask DisposeAsync()
    {
        UiJobHandle.VerifyExternalJoin("A running job cannot join scheduler shutdown. Use RequestStop.");
        return BeginShutdown();
    }

    private ValueTask BeginShutdown()
    {
        TaskCompletionSource completion;
        UiJobGroup[] groups;
        lock (_gate)
        {
            if (_shutdown is not null) return new ValueTask(_shutdown);
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _shutdown = completion.Task;
            groups = _groups.ToArray();
        }
        _ = ShutdownAsync(groups, completion);
        return new ValueTask(completion.Task);
    }

    private async Task ShutdownAsync(UiJobGroup[] groups, TaskCompletionSource completion)
    {
        var shutdown = Task.WhenAll(groups.Select(group => BeginGroupShutdown(group).AsTask()));
        try { await shutdown.ConfigureAwait(false); }
        catch (Exception)
        {
            _diagnostics?.TryWrite("scheduling", "scheduler.shutdown.failed", EventLevel.Warning);
        }
        _serial.Dispose();
        if (shutdown.Exception is { } error) completion.SetException(error.Flatten());
        else completion.SetResult();
    }

    private static string FailureMessage(Exception error) =>
        string.IsNullOrWhiteSpace(error.Message) ? error.GetType().Name : error.Message;

    private sealed record Flight(UiJobHandle Handle, UiJobOptions Options);
}
