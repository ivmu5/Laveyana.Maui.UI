# R03 – Workspace ownership and shutdown

English | [Русский](../../ru/workspace/v1-workspace-shutdown.md) · [Documentation](../README.md)

Window slot factories registered with View(slot, factory) transfer ownership
of a successfully accepted unattached, unique view to the workspace. Its
IDisposable or IAsyncDisposable contract is invoked once when the window closes;
async disposal takes precedence when both are implemented. Use
View(slot, factory, ownsView: false) for DI-owned or otherwise borrowed instances.
Page-provided sections are borrowed by the workspace, never disposed by it.
The presenter/page lifecycle or external owner releases them.

A rejected layout releases newly acquired factory views, including failures
during preparation before attachment. It does not dispose pre-existing cached
views, borrowed views or page sections. An invalid factory result already
parented or identified as another slot/page's view is not acquired. A factory
that throws before returning a view owns cleanup of its own partial allocation.
A rollback that cannot restore the layout makes the applier unavailable for
further rendering; recreate the window rather than operate on inconsistent state.

Resize remains synchronous. Asynchronous release of a rejected candidate starts
on the window dispatcher; another render is refused while the bounded candidate
batch is still releasing. Completed release errors are surfaced on the next
render or shutdown. No synchronous wait for async disposal is made on the UI
thread. If a render is refused while cleanup is pending, retry on the owner
after cleanup or on a later size/layout event. Async release implementations
must handle their own continuation affinity.

RequestStop is non-joining and safe in workspace/managed-navigation callbacks.
An external owner awaits DisposeAsync, sharing one completion. Public joins
from layout, navigation, owned-view disposal or shutdown callbacks are rejected rather than
deadlocking. Navigation is stopped and joined before visual teardown; clearing
page options during shutdown detaches sections without constructing a fallback
profile. The window attempts each independent visual teardown operation even
after an exception, releases owned views, joins asynchronous releases, then
disposes its DI scope. Failures are aggregated and retained as workspace.shutdown.
A failing third-party/native removal or disposer is not a guarantee of
successful native resource reclamation.

Close the workspace before closing its parent scope; the parent scope is not a
workspace lifetime coordinator. Quiesce model writers and complete persistence
before closing DI scopes (R02). If a dispatcher rejects teardown, UI operations
are not executed on an arbitrary thread; DI shutdown is still attempted.
Native Destroying requests shutdown but the platform need not wait for async
cleanup. Application-owned jobs, external resources and uncooperative callbacks
remain the responsibility of their owners. Overlay's internal fault isolation
is R04; this change isolates the workspace-level teardown steps.

## Explicit window ownership

Use `UiWorkspaceFactory.AttachOwned(window, existingWindowScope, owner)` when the application must join its own long-running operations before workspace teardown. Transfer an active, exclusive `UiScopeKind.Window` scope. The workspace uses that exact scope and does not subscribe to native `Window.Destroying`. Register an owner shutdown handler, stop and join application work, then await `workspace.DisposeAsync()` in a finally path before releasing the application/session scope. Do not independently close the transferred scope while the workspace is still attached. The normal `Attach` path continues to create and automatically close its own child scope.

For a persistent application-owned visual shell (for example a full-window visualization), `AttachOwnedIn(window, scope, host, owner)` attaches the same workspace to an empty `ContentView` already under the window's page. The shell remains intact on disposal. The caller must keep the host attached until explicit workspace shutdown; workspace overlays and navigation are scoped to this host, not arbitrary shell siblings.

Each window scope can be claimed by one workspace. Passing an already claimed scope to either explicit attach method throws `InvalidOperationException` and leaves the original workspace active. Create a separate window scope for each additional workspace.

## Existing notification host

For an application-owned visual shell that creates its notification host before workspace attachment, call `workspace.AdoptNotifications(host)`. This exclusively transfers lifetime ownership while preserving the original surface, cards, settings, style and frame source. Layout commits update the compact rail inset; workspace shutdown disposes the host but leaves the surrounding shell. Do not separately dispose the transferred host. `UseNotifications()` returns the adopted instance rather than creating another. Foreign, disposed and conflicting hosts are rejected before transfer. Use the regular `UseNotifications` API when a workspace can create and own its own notification surface from the beginning.
