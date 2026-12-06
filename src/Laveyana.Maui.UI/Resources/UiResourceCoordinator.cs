using Laveyana.Maui.UI.Core;

namespace Laveyana.Maui.UI.Resources;

/// <summary>Coordinates atomic CPU and I/O leases for cooperating work.</summary>
public sealed class UiResourceCoordinator : IDisposable
{
    private readonly object _gate = new();
    private readonly TimeProvider _clock;
    private readonly int _queueCapacity;
    private readonly long _agingTicks;
    private readonly LinkedList<Waiter> _pending = new();
    private readonly Dictionary<UiKey<UiResourceGroup>, UiResourceAmounts> _groups = new();
    private UiResourceProfile _profile;
    private UiResourceAmounts _inUse;
    private int _ordinaryCpu;
    private long _timestamp;
    private bool _disposed;

    /// <summary>Creates a coordinator with bounded waiting and priority aging.</summary>
    /// <param name="profile">The initial budget.</param>
    /// <param name="queueCapacity">The maximum number of waiting requests.</param>
    /// <param name="agingInterval">The interval between priority increases. The default is one second.</param>
    /// <param name="clock">The monotonic time provider. The default is the system provider.</param>
    public UiResourceCoordinator(UiResourceProfile profile, int queueCapacity = 256,
        TimeSpan? agingInterval = null, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(queueCapacity);
        var interval = agingInterval ?? TimeSpan.FromSeconds(1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero, nameof(agingInterval));

        _profile = profile;
        _clock = clock ?? TimeProvider.System;
        _queueCapacity = queueCapacity;
        long frequency = _clock.TimestampFrequency;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frequency);
        double ticks = Math.Ceiling(interval.TotalSeconds * frequency);
        _agingTicks = ticks >= long.MaxValue ? long.MaxValue : Math.Max(1L, (long)ticks);
        _timestamp = _clock.GetTimestamp();
    }

    /// <summary>Acquires all required permits together, waiting while the budget is occupied.</summary>
    /// <param name="request">The resource request and its group.</param>
    /// <param name="cancellationToken">Cancels the request before a lease is granted.</param>
    /// <exception cref="ArgumentException">The request is invalid.</exception>
    /// <exception cref="InvalidOperationException">The waiting queue is full.</exception>
    /// <exception cref="ObjectDisposedException">The coordinator is closed.</exception>
    public ValueTask<UiResourceLease> AcquireAsync(UiResourceRequest request, CancellationToken cancellationToken = default) =>
        AcquireAsync(request, cancellationToken, null);

    internal ValueTask<UiResourceLease> AcquireAsync(UiResourceRequest request, CancellationToken cancellationToken,
        UiResourcePriorityControl? priority)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.Validate();
        if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<UiResourceLease>(cancellationToken);

        long now = ReadTimestamp();
        Waiter waiter;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<UiResourceLease>(cancellationToken);
            ObserveTimestamp(now);
            if (priority is not null) request = request with { Priority = priority.Priority };
            if (!request.WaitForProfileChanges && !Available(request, useCurrentUsage: false).Covers(request.Minimum))
                return ValueTask.FromException<UiResourceLease>(new InvalidOperationException("The request cannot fit the current resource profile."));
            RemoveCancelled();
            if (_pending.Count == 0 && TryPlanGrant(request, null, allowSpareCpu: true, out var granted))
                return new ValueTask<UiResourceLease>(Grant(request, granted));
            if (_pending.Count >= _queueCapacity)
                return ValueTask.FromException<UiResourceLease>(new InvalidOperationException("The resource waiting queue is full."));

            waiter = new(this, request, cancellationToken, _timestamp, priority);
            waiter.Node = _pending.AddLast(waiter);
            Dispatch();
        }

        return AwaitLeaseAsync(waiter);
    }

    /// <summary>Applies a new budget to pending and future requests. Issued leases keep their permits.</summary>
    /// <param name="profile">The replacement budget.</param>
    /// <exception cref="ObjectDisposedException">The coordinator is closed.</exception>
    public void UpdateProfile(UiResourceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        long now = ReadTimestamp();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _profile = profile;
            ObserveTimestamp(now);
            Dispatch();
        }
    }

    internal void ChangePriority(UiResourcePriorityControl control, UiResourcePriority priority)
    {
        long now = ReadTimestamp();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            control.Set(priority);
            foreach (var waiter in _pending)
                if (ReferenceEquals(waiter.PriorityControl, control))
                    waiter.Request = waiter.Request with { Priority = priority };
            ObserveTimestamp(now);
            Dispatch();
        }
    }

    // Only called at a cooperative boundary, when all workers using the grant have joined.
    internal bool NeedsRebalance(UiResourceRequest request, UiResourceAmounts grant, UiResourcePriority priority)
    {
        long now = ReadTimestamp();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ObserveTimestamp(now);
            if (request.Priority != priority) return true;

            var available = _profile.Capacity.AvailableAfter(_inUse.Minus(grant));
            if (!request.IsCritical)
            {
                int ordinaryFree = _profile.Capacity.Cpu - _profile.ReservedCpu - (_ordinaryCpu - grant.Cpu);
                available = available with { Cpu = Math.Min(available.Cpu, Math.Max(0, ordinaryFree)) };
            }
            if (_profile.GroupLimits.TryGetValue(request.Group, out var groupLimit))
                available = available.Intersect(groupLimit.AvailableAfter(_groups.GetValueOrDefault(request.Group).Minus(grant)));
            if (!available.Covers(grant)) return true;

            bool eligiblePending = false;
            foreach (var waiter in _pending)
            {
                if (waiter.Token.IsCancellationRequested ||
                    !Available(waiter.Request, useCurrentUsage: false).Covers(waiter.Request.Minimum)) continue;
                eligiblePending = true;
                var minimum = waiter.Request.Minimum;
                bool overlaps = (grant.Cpu > 0 && minimum.Cpu > 0) ||
                    (grant.Reads > 0 && minimum.Reads > 0) || (grant.Writes > 0 && minimum.Writes > 0);
                if (overlaps && GetEffectivePriority(waiter) >= (int)priority) return true;
            }

            // Expand only when no eligible queued request needs a chance to run.
            return !eligiblePending && Math.Min(available.Cpu, request.MaximumCpu) > grant.Cpu;
        }
    }

    /// <summary>Gets a consistent snapshot of held permits and queued requests.</summary>
    public UiResourceUsage GetUsage()
    {
        lock (_gate) return new(_inUse, _pending.Count);
    }

    /// <summary>Closes admission and completes pending requests. Issued leases can still be released.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var waiter in _pending)
            {
                waiter.Node = null;
                waiter.Completion.SetException(new ObjectDisposedException(nameof(UiResourceCoordinator)));
            }
            _pending.Clear();
        }
    }

    internal void Release(UiResourceRequest request, UiResourceAmounts granted)
    {
        long now = ReadTimestamp();
        lock (_gate)
        {
            _inUse = _inUse.Minus(granted);
            if (!request.IsCritical) _ordinaryCpu -= granted.Cpu;
            var group = _groups[request.Group].Minus(granted);
            if (group == default) _groups.Remove(request.Group);
            else _groups[request.Group] = group;

            ObserveTimestamp(now);
            if (!_disposed) Dispatch();
        }
    }

    private static async ValueTask<UiResourceLease> AwaitLeaseAsync(Waiter waiter)
    {
        using var registration = waiter.Token.UnsafeRegister(static state =>
        {
            var item = (Waiter)state!;
            item.Owner.Cancel(item);
        }, waiter);
        return await waiter.Completion.Task.ConfigureAwait(false);
    }

    private void Cancel(Waiter waiter)
    {
        long now = ReadTimestamp();
        lock (_gate)
        {
            if (waiter.Node is null) return;
            Remove(waiter);
            waiter.Completion.SetCanceled(waiter.Token);
            ObserveTimestamp(now);
            Dispatch();
        }
    }

    private void Dispatch()
    {
        RemoveCancelled();
        RejectImpossible();
        while (_pending.Count > 0)
        {
            var waiter = Select(null, out _);
            if (waiter is null) return;
            if (!TryPlanGrant(waiter.Request, null, allowSpareCpu: _pending.Count == 1, out var granted))
            {
                waiter = Select(waiter.Request, out granted);
                if (waiter is null) return;
            }

            Remove(waiter);
            if (waiter.Token.IsCancellationRequested) waiter.Completion.SetCanceled(waiter.Token);
            else waiter.Completion.SetResult(Grant(waiter.Request, granted));
        }
    }

    private Waiter? Select(UiResourceRequest? blocked, out UiResourceAmounts granted)
    {
        Waiter? best = null;
        int bestPriority = -1;
        granted = default;
        foreach (var waiter in _pending)
        {
            var request = waiter.Request;
            if (!Available(request, useCurrentUsage: false).Covers(request.Minimum)) continue;
            UiResourceAmounts candidate = default;
            if (blocked is not null &&
                (ReferenceEquals(request, blocked) || !TryPlanGrant(request, blocked, allowSpareCpu: false, out candidate)))
                continue;

            int priority = GetEffectivePriority(waiter);
            if (priority <= bestPriority) continue;
            best = waiter;
            bestPriority = priority;
            granted = candidate;
        }
        return best;
    }

    private bool TryPlanGrant(UiResourceRequest request, UiResourceRequest? blocked, bool allowSpareCpu,
        out UiResourceAmounts granted)
    {
        granted = default;
        var available = Available(request, useCurrentUsage: true);
        if (blocked is not null) available = available.Intersect(BypassCapacity(request, blocked));

        if (!available.Covers(request.Minimum)) return false;
        int cpu = Math.Min(available.Cpu, allowSpareCpu ? request.MaximumCpu : request.PreferredCpu);
        granted = new(cpu, request.Reads, request.Writes);
        return true;
    }

    private UiResourceAmounts BypassCapacity(UiResourceRequest request, UiResourceRequest blocked)
    {
        // Keep enough capacity for the blocked request when its occupied resources drain.
        var spare = _profile.Capacity.AvailableAfter(_inUse).AvailableAfter(blocked.Minimum);
        if (blocked.MinimumCpu > 0 && !blocked.IsCritical)
        {
            if (request.IsCritical)
            {
                int unusedReserve = Math.Max(0, _profile.ReservedCpu - (_inUse.Cpu - _ordinaryCpu));
                spare = spare with { Cpu = Math.Max(spare.Cpu, unusedReserve) };
            }
            else
            {
                int ordinaryFree = Math.Max(0, _profile.Capacity.Cpu - _profile.ReservedCpu - _ordinaryCpu);
                spare = spare with { Cpu = Math.Min(spare.Cpu, Math.Max(0, ordinaryFree - blocked.MinimumCpu)) };
            }
        }

        if (request.Group == blocked.Group && _profile.GroupLimits.TryGetValue(request.Group, out var groupLimit))
        {
            var groupSpare = groupLimit.AvailableAfter(_groups.GetValueOrDefault(request.Group)).AvailableAfter(blocked.Minimum);
            spare = spare.Intersect(groupSpare);
        }
        return spare;
    }

    private UiResourceAmounts Available(UiResourceRequest request, bool useCurrentUsage)
    {
        var available = _profile.Capacity.AvailableAfter(useCurrentUsage ? _inUse : default);
        if (!request.IsCritical)
        {
            int ordinaryCapacity = _profile.Capacity.Cpu - _profile.ReservedCpu;
            int ordinaryAvailable = ordinaryCapacity - (useCurrentUsage ? _ordinaryCpu : 0);
            available = available with { Cpu = Math.Min(available.Cpu, Math.Max(0, ordinaryAvailable)) };
        }

        if (_profile.GroupLimits.TryGetValue(request.Group, out var groupLimit))
        {
            var group = useCurrentUsage ? _groups.GetValueOrDefault(request.Group) : default;
            available = available.Intersect(groupLimit.AvailableAfter(group));
        }
        return available;
    }

    private UiResourceLease Grant(UiResourceRequest request, UiResourceAmounts granted)
    {
        _inUse = _inUse.Plus(granted);
        if (!request.IsCritical) _ordinaryCpu += granted.Cpu;
        _groups[request.Group] = _groups.GetValueOrDefault(request.Group).Plus(granted);
        return new(this, request, granted);
    }

    private void RejectImpossible()
    {
        for (var node = _pending.First; node is not null;)
        {
            var waiter = node.Value;
            node = node.Next;
            if (waiter.Request.WaitForProfileChanges ||
                Available(waiter.Request, useCurrentUsage: false).Covers(waiter.Request.Minimum)) continue;
            Remove(waiter);
            waiter.Completion.SetException(new InvalidOperationException("The request cannot fit the current resource profile."));
        }
    }

    private void RemoveCancelled()
    {
        for (var node = _pending.First; node is not null;)
        {
            var waiter = node.Value;
            node = node.Next;
            if (!waiter.Token.IsCancellationRequested) continue;
            Remove(waiter);
            waiter.Completion.SetCanceled(waiter.Token);
        }
    }

    private void Remove(Waiter waiter)
    {
        _pending.Remove(waiter.Node!);
        waiter.Node = null;
    }

    private int GetEffectivePriority(Waiter waiter)
    {
        int priority = (int)waiter.Request.Priority;
        ulong elapsed = unchecked((ulong)_timestamp - (ulong)waiter.Enqueued);
        ulong promotions = elapsed / (ulong)_agingTicks;
        if (waiter.Request.IsCritical) return priority;
        return priority + (int)Math.Min(promotions, (ulong)((int)UiResourcePriority.High - priority));
    }

    private long ReadTimestamp()
    {
        try { return _clock.GetTimestamp(); }
        catch (Exception) { return Volatile.Read(ref _timestamp); }
    }

    private void ObserveTimestamp(long now) => Volatile.Write(ref _timestamp, Math.Max(_timestamp, now));

    private sealed class Waiter(UiResourceCoordinator owner, UiResourceRequest request, CancellationToken token, long enqueued, UiResourcePriorityControl? priority)
    {
        public UiResourceCoordinator Owner { get; } = owner;
        public UiResourceRequest Request { get; set; } = request;
        public UiResourcePriorityControl? PriorityControl { get; } = priority;
        public CancellationToken Token { get; } = token;
        public long Enqueued { get; } = enqueued;
        public TaskCompletionSource<UiResourceLease> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public LinkedListNode<Waiter>? Node { get; set; }
    }
}
