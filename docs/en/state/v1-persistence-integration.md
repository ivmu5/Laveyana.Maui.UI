# S03 – Automatic persistence integration

English | [Русский](../../ru/state/v1-persistence-integration.md) · [Documentation](../README.md)

Automatic persistence is opt-in. The store protects a canonical generated entity as
soon as a committed persistent source property changes, before UI observers run.
A no-op batch, a rejected RAM transaction, a computed-only change or a transient-only
change does not create a dirty ticket. Manual mode remains available for existing
non-generated entities.

```csharp
var store = new EntityStore<Guid, TrackState>(
    new() { TrackObservableChanges = true, StrongCapacity = 2000 }, loader);
var saver = new UiQueuedEntitySaver<Guid, TrackState, string>(
    store, provider, snapshotSelector: snapshot => snapshot.Get(TrackState.ObservableKeys.Title));

// Construct and initialize loader results on their state owner, before returning them.
var track = owner.Create(() => new TrackState { Id = id });
store.Register(track);
track.Title = "New title"; // on the owning context

// Option A: run one flush through the application's I/O job policy.
await saver.FlushAsync(stopping);
// Option B: use a lifetime-owned loop that waits for work without polling.
await saver.RunAutoSaveAsync(TimeSpan.FromMilliseconds(100), stopping);
```

The snapshot selector must be pure and thread-safe and return a detached immutable
payload. It runs outside both store and queue locks. Select persistent source values,
not transient or computed values or mutable objects contained in the shallow snapshot.
The write revision is the current model's RAM revision; a provider requiring a durable
revision across reloads must maintain its storage version separately. Dirty tickets
are store-local confirmation tokens, not server revisions.

The bounded queue coalesces snapshots and updates existing queued keys before admitting
additional keys. Overflow stays strongly retained in the store, not discarded.
Provider failures, cancellation and partial acknowledgements preserve unconfirmed data.
An older acknowledgement cannot clear a later dirty ticket. A save loop exits on a
provider error or a no-progress response; the caller owns retry/backoff and cancellation.
Do not hold scheduler CPU or I/O permits during idle waiting. Use the existing explicit
flush API when the application needs per-batch resource admission.

Use a single persistence saver per tracked store; do not mix automatic and manual
snapshot producers for the same key. Stop and join the loop, quiesce producers, then
use FlushAndCloseAsync and inspect its result before disposing the enclosing DI scope.
The default RequireClean policy refuses shutdown with any dirty ticket, including manual
ones. Disposing a store itself does not save data; Discard must be explicitly selected
for ephemeral state. See [shutdown safety (R02)](v1-persistence-shutdown.md).
RAM-first edits are not crash-durable until acknowledged.

This stage tracks generated scalar/source properties. Collection membership has its own
revision stream and still requires explicit persistence. Multiple RAM transaction
participants are not guaranteed to form one atomic provider write; this needs a durable
transaction/outbox contract. SQLite, durable revision mapping, remote synchronization
and managed collection persistence are not implemented here. Models must not escape
to concurrent mutators before registration/loading completes.
