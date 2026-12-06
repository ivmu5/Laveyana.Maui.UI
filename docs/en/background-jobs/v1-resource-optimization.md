# S04 – Cooperative resource redistribution

English | [Русский](../../ru/background-jobs/v1-resource-optimization.md) · [Documentation](../README.md)

Resource grants are accounting permits, not pinned OS threads. Existing grants are
not revoked mid-operation. At a checkpoint a job releases and reacquires its
grant when its priority changes, when a profile no longer covers the grant,
when eligible equal/higher-priority overlapping work is waiting, or when spare
CPU can increase the grant. Critical remains strictly above aged ordinary work.

```csharp
var job = group.Submit(new UiJobOptions(new(group.Resources, 1, 4, 8)),
    async context =>
    {
        await context.ForEachAsync(tracks, async (track, token) =>
        {
            await AnalyzeTrackAsync(track, token);
        });
        return true;
    });
scheduler.SetPriority(job, UiResourcePriority.High);
```

ForEachAsync consumes the input lazily in waves no larger than the current CPU
grant. It joins every started worker before a checkpoint may change the grant.
Items must be independent and must not use nested context waits, checkpoints or
parallel APIs. Do not start detached work or independently oversubscribe the
grant. Progress reporting is caller-owned. A failure ends the wave after
workers have joined, with no automatic item retry; whole-job retry retains its
existing semantics.

Priority changes reorder already queued resource requests, and a running job
adopts the new priority at a checkpoint. Changing a profile can temporarily
leave grants above the new budget until cooperative work yields. Long items
therefore delay redistribution; use smaller work units where practical.
Explicit Critical requests can use the configured reserve. Aging stops at High.

Requests that cannot fit the current profile wait for future changes by default
(for example a zero-budget pause). Set WaitForProfileChanges=false for fail-fast
admission and rejection if a later profile or priority change makes a queued
request impossible. Existing group limits and atomic CPU/I/O accounting remain.

The scheduler does not automatically infer processor load, device temperature,
GPU, RAM or the real-time audio deadline. Keep real-time audio outside this
scheduler. Tune budgets and work-unit sizes using device measurements. A CPU
wave assumes each item consumes at most one CPU worker and holds the job's
shared I/O allocation; it does not allocate per-item I/O permits.
