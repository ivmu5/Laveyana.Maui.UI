# R02 – Safe persistence shutdown

English | [Русский](../../ru/state/v1-persistence-shutdown.md) · [Documentation](../README.md)

If the retention clock fails while a confirmed ticket is being applied, the store uses its last observed timestamp. The normal ticket comparison still protects newer edits.

Every EntityStore counts all current dirty tickets (manual and automatically
tracked) in DirtyCount. TrackedDirtyCount remains the automatic subset.
The count is maintained under the same lock as ticket transitions, not by
scanning the registry. A stale acknowledgement cannot decrement it.

Default DisposeAsync uses RequireClean. If any dirty ticket or admitted save
exists, shutdown is refused before cancellation or registry removal. The
owner can retry after acknowledging writes; a refusal is not cached as
a terminal shutdown. Accepted shutdown has one shared task and joins loaders.

For intentionally temporary RAM-only data, configure ClosePolicy = Discard
or explicitly call CloseAsync(UiEntityClosePolicy.Discard). Even Discard
refuses to race in-flight or waiting flushes. The store does not decide which
data is durable based on whether a loader exists.

```csharp
// Before disposing the containing session/DI scope:
// stop mutations, stop the automatic loop and await it, join other flush callers.
var result = await saver.FlushAndCloseAsync(maximumBatches: 1024, cancellationToken: stopping);
if (!result.TryGetValue(out var confirmedWrites))
{
    // Keep ownership of the store and surface the error or cancellation.
    // Retry later or ask for an explicit decision to discard.
}
```

FlushAndCloseAsync counts provider-confirmed writes (including confirmations
that may have been superseded). It sends bounded batches, requires progress,
and closes using RequireClean only after the queue and total dirty count
are empty. A manual dirty ticket without an enqueued snapshot is an explicit
persistence.unsaved failure. A partial drain may have durably saved earlier
batches; cancellation, provider rejection, zero progress or batch limit do not
rollback acknowledgements and do not discard remaining tickets. Final accepted
shutdown is not cancellable. A failure during loader cleanup can occur after
shutdown is accepted; inspect IsClosed and do not assume the store reopened.
A drain will not report success for a store already closed by another caller,
including an explicit Discard. Ordinary CloseAsync/DisposeAsync remain idempotent.

ActiveSaveCount includes queued flush callers and provider/selector/observer
execution. Callbacks cannot join flush, auto-save, drain or store shutdown,
even across saver types, while their logical ExecutionContext is active.
External independent flushes still serialize per saver. Captured contexts
expire after the callback scope ends. Suppressed ExecutionContext flow and
arbitrary application locks are outside this guard. Save observers are
post-acknowledgement; their exceptions remain in the batch report.

The application must quiesce all model writers (including direct model
mutations), stop and join auto-save and other producers, and call drain
before DI scope disposal. A store cannot freeze arbitrary external model
references. A close racing an unannounced model mutation is not a supported
durability protocol. Dirty checks protect registered tickets, not uncommitted
model edits, external files or independently persisted collections. A failed
DI scope disposal is not a retryable session lifecycle; drain first. The
provider remains responsible for actual durable acknowledgement semantics.

Use one saver per store. R02 covers safe shutdown. [R07](v1-persistence-backpressure.md)
covers fair scheduling of continuously edited keys. SQLite, server sync, an
outbox, atomic multi-entity writes, a global dirty memory quota, and crash
recovery before acknowledgement are outside this mechanism.
