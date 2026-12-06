# R07 – Fair save scheduling and cooperative backpressure

English | [Русский](../../ru/state/v1-persistence-backpressure.md) · [Documentation](../README.md)

Pending keys use an explicit FIFO ring. Replacing a snapshot retains its
position. An attempted batch moves its keys to the tail before the provider
call, allowing retries to reach other queued keys. Tracked dirty entities
have a separate ring, also rotated on an attempt. With capacity one,
continuously edited tracked entities yield their position even after a
superseded confirmation. No unconfirmed ticket is cleared by rotation.
If every queued write fails, keys outside the full queue cannot progress.
Automatic saving still stops on errors or no progress; the caller owns retry.
Manual producers must retry refused enqueue attempts fairly.

DirtyHighWatermark (default 1024) is a soft count threshold, not a byte quota
or reservation. Call WaitForDirtyCapacityAsync before a bounded chunk of
edits, outside model updates, transactions and resource leases. Multiple
producers can overshoot. Direct model edits still commit and remain protected.
Only current confirmations decrease the count. Cancellation or store closure
wakes waiters. Persistence callbacks cannot wait for their own capacity.
A running saver is needed to make progress.

GetDirtyUsage samples total dirty count, tracked subset, active saves, threshold
and oldest continuous dirty age in O(1). Age starts at the clean-to-dirty
transition, uses Stopwatch monotonic time and survives retries and edits.
GetUsage reports completed admitted flush calls, failures, cancellations,
confirmed and superseded confirmations, capacity rejections, last elapsed
duration including semaphore wait and observers, and last error code.
Samples are separate, not a cross-object atomic snapshot. No keys or payloads
are exported by these counters.

AutomaticBatchDelay optionally inserts a cancellable delay between automatic
batches while work remains; default zero preserves existing scheduling.
Explicit FlushAsync and FlushAndCloseAsync are not throttled. Auto-save is
intended for tracked changes, not as the only wakeup source for manual
enqueues; explicitly schedule manual writes. Keep one saver per store.

This is not a hard memory cap, outbox, retry engine or guarantee of provider
progress. Byte budgets and reservations require application cooperation.
Linked list nodes cost memory per dirty key; retries and repeated edits do
not allocate new nodes for already dirty/queued keys. Device measurements
remain pending.
