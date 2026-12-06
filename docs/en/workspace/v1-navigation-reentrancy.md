# R01 – Navigation callback and shutdown safety

English | [Русский](../../ru/workspace/v1-navigation-reentrancy.md) · [Documentation](../README.md)

Navigation confirmation, preparation, apply, rollback, cleanup and presenter shutdown
are guarded logical callbacks. An attempt to navigate from one of these callbacks,
including into another scope, returns Failed with code navigation.reentrant instead
of entering a potentially cyclic wait. Awaiting any navigation scope or tabs disposal
from a callback throws InvalidOperationException before starting shutdown. This is
intentionally conservative across scopes: simultaneous transitions may otherwise
form a cycle. Independent external requests continue to prepare concurrently, and
the commit gate still serializes application. Changed observers run after the
callback guard is released, preserving existing reentrant notification ordering.

Use RequestStop() from a callback to close admission and signal cancellation without
joining. An external owner awaits DisposeAsync, which shares one completion across
callers, cancels and joins in-flight operations, and shuts down children. RequestStop
is idempotent; shutdown errors remain observable through DisposeAsync and LastCallbackError.

For a simple follow-up in the current scope, use TryDeferNavigate(address).
Only one request is accepted per transition; it is dropped unless the transition
commits. It executes after the preparation is disposed and Changed delivered, using
the original cancellation token and expected committed snapshot. If another
transition has already changed the history, the follow-up is superseded. The
original operation awaits the follow-up but returns its original outcome/snapshot;
inspect the current Snapshot or Changed for the subsequent navigation. A follow-up
cannot schedule another follow-up. Failure of the follow-up is reported through
LastCallbackError. For complex chains or child startup, perform navigation from the
external caller after the original await; do not await it in presenter callbacks.

The logical guard flows across awaits and UiDispatcherExtensions.InvokeAsync,
including dispatchers that do not natively flow ExecutionContext. It expires
when the operation ends and does not retain the scope thereafter. A custom
dispatcher or detached operation that suppresses ExecutionContext flow is outside
this guard. Cancellation remains cooperative; callbacks must eventually return.
This does not prevent arbitrary application lock cycles or synchronous UI waits.

Regression tests exercise all five transition callback phases, cross-scope
reentrancy, a non-flowing dispatcher, cooperative self-stop and child teardown,
shutdown callback reentrancy, bounded deferred navigation, stale/failing requests
and expiration of captured callback contexts.

## Managed window coordination

UiNavigationService extends the same guard to the entire admitted command, including input handlers and Changed observers. Standalone scope Changed observers keep their original reentrant behavior. Managed callbacks cannot await another command or disposal (even of a different window); use TryDeferNavigate in the presenter or schedule a new command after the external await. The deferred transition stays within the admitted command; there is no second queue.
