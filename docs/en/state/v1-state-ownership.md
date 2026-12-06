# V1 state ownership (S01)

English | [Русский](../../ru/state/v1-state-ownership.md) · [Documentation](../README.md)

Every generated model hierarchy has one owner captured during construction. By default
this is the creating managed thread. Generated collections inherit that same owner;
standalone collections and RAM contexts use the current construction owner or thread.
The owner is immutable. It is not safe to construct a model on a worker and subsequently
mutate it on a different UI thread without constructing it under the intended owner.

## Shared state

Create one owner for a scope whose data is shared. The dispatcher must actually serialize
its callbacks and report access correctly. Use a scope/application owner, not a dispatcher
whose lifetime ends before shared models do.

```csharp
var owner = new UiStateOwner(applicationDispatcher);
var track = await owner.CreateAsync(() =>
{
    var model = new TrackState { Title = "Initial" };
    ((IObservableState)model).CaptureSnapshot();
    return model;
}, cancellationToken);

// On a worker: compute or load plain data, then dispatch the state edit.
await owner.InvokeAsync(() => track.Title = newTitle, cancellationToken);
```

Construction factories are synchronous. For asynchronous database loaders, await I/O
first and construct the canonical model via the owner afterwards. A default thread owner
has no message pump and rejects dispatch from another thread; applications needing
cross-thread writes must supply a suitable dispatcher.

Initialization and computed getters require the owner. Once initialized, committed
snapshots can be captured on any thread; the underlying values are not deep copies of
mutable reference types. Read ordinary source getters and live collection contents on
the owner. Simple getters remain direct reads, not implicit cross-thread barriers.
Use captured collection entries on the owner and copy the data required by workers.

Mutation, batches, generated event subscription changes, managed observer lifecycle,
collection view refresh/disposal and transaction participants check owner access.
Standard MAUI bindings may be used directly when the model and windows share an owner.
For windows on different contexts, subscribe on the model owner and forward immutable
snapshot data via each window's dispatcher; unsubscribe on the state owner. Do not bind
a model owned by another thread directly or use a dispatcher that allows concurrent
mutations. Existing custom base-class event publishers and developer-supplied collection
properties retain their own synchronization contract.

This stage does not implement a dedicated worker-thread dispatcher or automatic
cross-window binding adapters. Those remain integration work where separate UI threads
are required. The core has no background polling or task allocation per property write.
