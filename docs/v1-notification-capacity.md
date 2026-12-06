# R08 – Bounded notification presentation

A notification host has one immutable UiNotificationPolicy, supplied through
UiNotificationStyle.Policy. Defaults preserve the existing four transient
cards and eight retained results in split flow (three without the rail), and
add a limit of 32 simultaneously running cards. Limits apply to direct callers,
job cards and grouped cards together. Removing cards does not cancel jobs.

Use TryShowNotification for producers that can encounter capacity pressure.
False means no card was admitted, and no card tree was constructed. Existing
ShowNotification preserves its signature but throws InvalidOperationException
when admission is refused. Producers should handle refusal explicitly rather
than continuously retrying from the UI thread. The policy does not enqueue
unbounded pending requests. Counts describe live logical cards, including
cards that are animating their dismissal until removed.

Priority controls retention, not scheduling or z-order. A new transient with
a lower priority than all transient cards in a full host is refused. Otherwise
the lowest-priority oldest completed card yields. An operation's completion
is never refused, but its result may immediately be evicted if higher-priority
results fill its category. Failed and warning outcomes are promoted to at
least High. Running cards are not evicted to make room. IsDismissed tells
a caller whether its card is being removed or has been removed. Completed
results are a bounded UI history, not a durable diagnostic log.

```csharp
var notifications = workspace.UseNotifications(new UiNotificationStyle
{
    SplitNotificationFlow = true,
    Policy = new()
    {
        MaximumRunning = 32,
        MaximumTransient = 4,
        MaximumRetained = 8,
        ProgressFramesPerSecond = 30,
    },
});

if (notifications.TryShowNotification("Import", "Preparing",
    out var card, running: true))
{
    // Update and complete this handle on the owner.
}
```

## Explicit groups

ObserveJobs accepts MaximumActive (8 cards by default), MaximumGroupSize
(64 jobs per group by default, configurable up to 1024), and UpdateInterval
(150 ms default, minimum 50 ms). TryTrackGroup accepts a fixed nonempty list
of distinct previously untracked job handles, including mixed result types.
The group consumes one active-card slot. Overlap with an existing card or
group and capacity refusal return false; duplicate members are invalid.
TrackedJobCount counts all jobs represented by actively tracked cards.
Single-job TryTrack remains idempotent for known handles.

```csharp
var adapter = notifications.ObserveJobs(new()
{
    MaximumActive = 8,
    MaximumGroupSize = 64,
    UpdateInterval = TimeSpan.FromMilliseconds(150),
});

bool admitted = adapter.TryTrackGroup(analysisHandles, "Analyze library");
```

Progress is an equal-weight average of unfinished members' progress and
one unit for each terminal member, not a duration-weighted estimate of
remaining work. Progress is indeterminate if an unfinished member has no
valid progress. The card reports terminal count and failed/cancelled counts.
A failure determines Failed, mixed success/cancellation determines Warning,
all-cancelled determines Cancelled, and all-success determines Succeeded.
The group offers Cancel for all unfinished members, not individual pause,
resume, retry or error details. Completion actions are application-owned.
Grouping is explicit and fixed membership; the adapter does not infer
equivalent jobs, merge unrelated workloads or manage their execution.

## Presentation workload and diagnostics

Repeated identical direct Update calls avoid refreshing unchanged text or
progress. Direct Update still applies changed state immediately on the UI
owner; it is not an asynchronous producer queue. Use the job adapter for
sampled progress. The shared display clock continues to drive card
transitions, while progress drawing passes are capped by the configured
cadence. This does not reduce the global frame scheduler's subscription
rate. The standalone progress timer uses the same configured cadence.
One outstanding reveal callback/scroll operation per host coalesces a
burst to the latest pending target; native scrolling must complete before
another reveal is scheduled. Closing, removal and pause clear pending
targets as appropriate.

On unload or external display pause, recurring job samples, progress
drawing and expiry timers stop. Resumption samples current job state and
restarts applicable expiry deadlines. A hidden window does not cancel
its jobs. Existing in-flight native animation/scroll callbacks are not
forcibly interrupted; external frame motions are settled on pause.

GetUsage exposes running/transient/retained counts, admission rejection,
retention eviction and progress drawing pass counters. LastError records
the latest observed sampling/reveal failure. An exception while sampling
one job/group removes that presentation and allows the other cards to
continue; it does not cancel or alter the underlying job. Retrying tracking
after this presentation failure is possible. Callback/dispatcher/native
failures elsewhere in the visual tree can still affect physical cleanup.
No guarantee of native reclamation or measured device-level savings is
made by the portable tests.

R08 tests cover capacity and priority, grouping and mixed results,
duplicate/overlap refusal, host-level job admission, coalesced reveal,
hidden sampling, 120 synthetic display ticks, and sampling failure isolation.
Actual Windows/Android animation, scrolling, memory and CPU cost remain
device acceptance tasks.
