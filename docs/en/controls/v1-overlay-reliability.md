# R04 – Overlay dismissal and fault isolation

English | [Русский](../../ru/controls/v1-overlay-reliability.md) · [Documentation](../README.md)

An overlay session logically closes once, including all descendants, in
top-to-bottom visual teardown order. Each removal, subscription release,
animation stop, input-state update and focus restoration is attempted
independently. Completion is delivered after those attempts, even if a native
component or external callback throws. Check session.CloseError after Completion
for a batch cleanup diagnostic. Close() returns true when logical dismissal was
accepted, not a guarantee of native resource reclamation. The content is still
borrowed; its owner is responsible for disposal. Existing close reasons remain
unchanged; Faulted identifies failure during opening or placement.

UiOverlayHost.LastError records the most recent failure; OpenCount is a logical
count on the owner. Recoverable presentation/cleanup exceptions do not prevent
subsequent overlays. Back/Cancel returns Failed on cleanup failure, never falls
through to page navigation on that same command. A menu action is skipped if its
dismissal reports a cleanup error; action exceptions are reported separately
after dismissal. The action is not retried. Focus restoration stays inside the
remaining top overlay, if any, and checks effective ancestor enabled state.
Actual focus transfer requires a native handler and is not guaranteed by
portable tests.

If physical attachment remains after cleanup or active/modal restoration
throws, IsFaulted becomes true. New overlays are refused and routed commands
fail rather than navigate behind an inconsistent modal. The host attempts to
disable and remove all closed surfaces; at shutdown it retries residual entries
once and resets modal state. Recreate the window to recover a faulted host.
Errors are aggregated during shutdown and Workspace still attempts other
teardown steps. Native setter failures can leave a platform tree inconsistent;
no arbitrary-thread fallback or claim of guaranteed native recovery is made.

Automatic placement exceptions dismiss the affected overlay and descendants
instead of escaping the UI dispatcher or repeating on every size event. A
rejected/throwing dispatcher is diagnosed, and a later geometry change can
retry. Unload while mutating the stack is deferred until that mutation ends.
Show still throws when a synchronous opening operation fails; a placement fault
can instead produce a session already closed with Faulted. Custom callbacks
must not synchronously re-enter the visual tree or block the window owner.

The portable suite checks nested teardown with injected animation failure,
Back failure and active modal restoration, faulted modal state, menu action
failure, opening rollback with borrowed content, and dispatcher retry. Physical focus, keyboard and native pointer
acceptance remains to be verified on Windows/Android.
