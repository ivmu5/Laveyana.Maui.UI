# R08 – Bounded notification presentation

English | [Русский](../../ru/controls/v1-notification-capacity.md) · [Documentation](../README.md)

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

`UiNotification.Update` preserves the existing buttons when action labels and
callbacks are equal in the same order. Pass an empty list to clear the buttons.
Omit the actions argument to leave the current buttons in place. The card
remembers the last rendered actions so callers can edit a list and submit it
again to replace a label or callback.

The host detaches click handlers when it replaces or removes action buttons.
If a custom button factory fails while preparing result actions, the current
actions stay available and the caller can retry completing the card. Run
updates and completion on the host's UI thread.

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

## Accumulating transient events

Use TryAppendNotification with an explicit ordinal key scoped to one host
for repeated actions such as adding tracks to a playback queue. An existing
live card with that key is updated in place; no additional card or entrance
animation is created. Different keys never merge even when their title is
identical. Each accepted call counts one event, including repeated identical
text. The latest title is displayed with the total count, and priority can
increase but not decrease within the current card. The card stays in its
existing position (retention age is still based on original admission).
The normal transient expiry timer is restarted, subject to hover and
presentation pause. A collapsed card remains collapsed.

```csharp
bool shown = notifications.TryAppendNotification(
    "player.queue.add",
    "Added to queue",
    $"{track.Artist} — {track.Title}",
    out var card);
```

UiNotificationPolicy.MaximumAccumulatedItems defaults to 8 (range 1–128).
Only the newest item lines are stored, in chronological order, with an
omitted-earlier-count prefix and a total in the title. Each item contributes
one logical line (embedded line breaks are replaced with spaces) and is
limited to 512 UTF-16 code units, with ellipsis for longer text. The counter
saturates at long.MaxValue. A notification is not a permanent event log;
application queue contents remain the source of truth. No entity references
are retained by the accumulator.

Appending to a matching live card does not require another admission slot.
If the old card has expired, is exiting, was evicted, manually dismissed,
or cleared, a later event needs a new card and obeys normal priority and
capacity policy. If that admission is refused the method returns false,
with no pending event history. Ordinary ShowNotification calls and job
groups are unaffected. Marshal calls from background work to the owning UI thread.

Use `TryAppendNotificationBatch` when one operation adds several items. Pass the
most recent display lines in order and the full event count. The host refreshes
the card and expiry once. For example, an import that adds 10,000 tracks can
supply its last eight names. The preview shows those names and the title counts
all 10,000 additions. Subsequent single and batch updates can use the same key.

Accumulated cards update their text immediately. Preview formatting writes into
one output string and normalizes line endings in the contributed item, avoiding
an intermediate buffer large enough to hold the full preview. The count, capacity,
priority, expiry and ordinary/background placement policies are independent of
this formatting. The portable tests exercise one card with 1, 10, 1,000 and
10,000 events and compare preview allocations with the previous builder.
