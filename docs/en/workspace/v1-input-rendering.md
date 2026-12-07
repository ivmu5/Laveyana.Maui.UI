# S07 – Input and rendering reliability

English | [Русский](../../ru/workspace/v1-input-rendering.md) · [Documentation](../README.md)

Escape defaults to Back, using the normal modal, overlay, focus, nested and page
history, workspace and Home routing order. Explicit programmatic Cancel still
only dismisses temporary navigation pages. Hardware presses preserve the optional
Gesture on UiInputRequest, including when a Back hold becomes Home. Escape never
starts a Home hold timer. Gesture remapping remains supported; applications that
previously registered Cancel-only focus handlers should accept Back as well.

When WinUI chrome is connected to the router, physical Escape exits fullscreen
in the Focus layer (after modal/overlay handlers and before page history).
Explicit Cancel retains the existing workspace fullscreen action. On Android,
an unhandled physical Escape does not invoke the native system Back fallback;
system and mouse Back keep the existing behavior. An explicit platform-layer
target may still handle Escape. Native input ordering and IME behavior need
physical-device validation. For the current platform fallback rules, see the
[window navigation guide](v1-navigation-service.md).

A throwing shared frame callback is counted and detached; other callbacks keep
receiving frames. FailedCallbacks includes callback failures, while SourceFailures
counts startup/shutdown faults. LastError records a stable error code and message,
not the failing view or delegate. SubscriberCallbacks counts attempted deliveries.
UiAnimationCoordinator exposes FailedFrameCallbacks, FrameSourceFailures and
LastFrameError. A failed managed activity suspends itself; explicit Resume may
retry it after the application fixes the cause. Lifecycle transitions may also
resume managed activities. A direct scheduler subscriber must subscribe again.

Failed source startup invalidates its generation, detaches affected subscribers
and propagates the exception. Source disposal errors are recorded rather than
escaping the frame or interrupting later teardown. Stale callbacks cannot deliver
after a generation change. A source factory must clean up partial startup itself;
a broken external IDisposable may fail to release native resources, which the
scheduler cannot guarantee. All frame APIs and source ticks remain UI-owner-only.
Finite animation failures continue to fault their own tasks.

`UiNotificationHost` ignores nested display ticks while a batch of motions runs.
If one motion fails, the host records `notification.motion` in `LastError`,
attempts that motion's cleanup, and advances the other motions. Notification
transitions use source timestamps to determine progress.

No additional per-frame list copy, polling task or exception allocation on the
normal callback path is introduced. Native frame-loop APIs used directly outside
the shared scheduler retain their callback contract. Actual FPS, frame-time
percentiles and native handler cleanup remain device-test tasks for S08.


## Point-anchored overlays and modal dimming

Use `workspace.UseOverlays().Show(content, new UiOverlayOptions { AnchorPoint = point, IsModal = true, DismissOnOutsideTap = true })` for context menus opened at a cursor or touch point. The point is in device-independent coordinates relative to the workspace root, not screen pixels or a child control. It is fixed for the session, clamped to the current viewport on resize, and the menu flips horizontally and vertically when space permits. An element Anchor continues to follow its element. Anchor and AnchorPoint cannot both be set; non-finite points are rejected before attachment.

Set `host.ModalBackdropOpacity` on the owner dispatcher (0 through 1, default 0.26). It updates the one dimming scrim under the first hosted modal; nested blockers do not accumulate dimming. Zero leaves the modal input blocker in place. The setting does not affect non-modal popovers or independently configured workspace modal sections. Native hit testing with zero opacity and physical pointer geometry still require platform acceptance.
## Optional Windows mouse compatibility backend

`UiWindowsInputAdapter.Attach(window, router, useNativeMouseMessages: true)` requests a top-level HWND subclass for XBUTTONUP, NCXBUTTONUP and browser Back/Forward WM_APPCOMMAND. This mode is exclusive: WinUI pointer handlers are not attached when the subclass succeeds; keyboard handlers continue to use WinUI. A handled XBUTTONUP is consumed before default processing can synthesize another command. The mode preserves release-only behavior (no mouse hold actions). `UsesNativeMouseMessages` reports whether installation succeeded; if it did not, the normal WinUI pointer backend remains active. All commands use the configured router and must be detached on the window thread. Failed removal disables the application callback immediately and leaves the inert hook rooted until native destruction. This mode covers messages actually received by the top-level HWND, not arbitrary child HWNDs or drivers that independently report multiple distinct commands. Verify client/caption mouse buttons, browser-command-only mice, repeated open/close and physical key focus on Windows hardware before selecting it as a product default.


## Point-anchored overlays and modal dimming

Use `workspace.UseOverlays().Show(content, new UiOverlayOptions { AnchorPoint = point, IsModal = true, DismissOnOutsideTap = true })` for context menus opened at a cursor or touch point. The point is in device-independent coordinates relative to the workspace root, not screen pixels or a child control. It is fixed for the session, clamped to the current viewport on resize, and the menu flips horizontally and vertically when space permits. An element Anchor continues to follow its element. Anchor and AnchorPoint cannot both be set; non-finite points are rejected before attachment.

Set `host.ModalBackdropOpacity` on the owner dispatcher (0 through 1, default 0.26). It updates the one dimming scrim under the first hosted modal; nested blockers do not accumulate dimming. Zero leaves the modal input blocker in place. The setting does not affect non-modal popovers or independently configured workspace modal sections. Native hit testing with zero opacity and physical pointer geometry still require platform acceptance.


## Adaptive sheets and navigation-owned modal Back

Set `UiOverlayOptions.Placement = UiOverlayPlacementMode.AdaptiveBottomSheet` to fill the workspace width and align to the bottom in portrait viewports narrower than `BottomSheetBreakpoint` (default 836 DIP). Landscape or wider windows retain centered/anchored placement. `BottomSheet` always selects the sheet. `BottomSheetTopInset` reserves top space (default 36 DIP; tiny viewports preserve at least half the height). Content is remeasured against the sheet viewport; resize does not replace the session. A supplied element anchor must remain attached and visible even in sheet mode. The root's own safe-area/keyboard geometry governs the available viewport; no drag-to-dismiss or animation is implied.

A modal with `BackNavigationScope = scope` delegates Back and Cancel to that exact deepest active scope of the same window, inside the already admitted command. Do not call another navigation command from a presenter or input callback. The navigation presenter must implement reversible closing/reopening and result ownership; the host does not close the session itself for this mode. Forward and unrelated commands remain blocked. An inactive, foreign, exhausted or rejected scope cannot fall through to another page. Requires IsModal and DismissOnBack, with outside dismissal disabled. Normal modal close and window shutdown behavior are unchanged. Direct programmatic session.Close remains available to the presenter; do not use it as a substitute for navigation. Physical safe-area, keyboard and focus acceptance remain platform-specific.


## Captured-pointer gesture overlays

`host.Show(visual, new UiOverlayOptions { PointerCaptureOwner = source, DismissOnOutsideTap = true })` presents a short-lived full-viewport visual surface over an already captured pointer. It never disables the source or transfers focus; the visual frame is input-transparent, and a full-size blocker consumes new pointer gestures. The caller's native gesture adapter must continue forwarding movement, release and cancellation to the overlay's visual logic and close the exact session. Back/Cancel dismiss the session, while other routed commands are consumed. This is not a true keyboard/accessibility modal or a native pointer-capture API. It is exclusive (no parent/child overlays), requires an available enabled source in the same workspace, and cannot be combined with modal, anchor, initial-focus or navigation-owned options. Unload, detach, disable, hiding the source, or a higher workspace modal invalidates the session. Native pointer capture survival and blocker hit testing must be verified on each platform; use an ordinary modal for persistent click-driven menus.


## Visual-only exit transitions

Exit fades are opt-in. Connect an existing owner-thread display clock using `host.ConfigureExitFrames(() => ...)`, schedule frames while `host.NeedsExitFrames` is true, and pass monotonic seconds to `host.AdvanceExitFrame(timestamp)`. Set `ExitFadeSeconds` (0–1) in overlay options; a modal can fade its scrim without any visual factory. For a card fade, optionally supply `ExitVisualFactory` returning an independent, unattached, decorative view (not the original content or interactive controls). This is not a native screenshot API. No caller-owned view or session is retained by the visual effect.

The original card detaches and modal input/focus are restored synchronously, before completion; a decorative surface never blocks routed commands or touches. Only a single, last, clean ordinary dismissal (Back, action, outside tap, programmatic) can create an exit. Navigation-owned editors, captured gestures, nested close, faults and shutdown skip it. A new overlay, root resize, modal isolation, layout transaction, or explicit `FinishExit()` removes the decoration immediately. Suspend or reduce motion by finishing the effect and detaching the consumer. Factory or visual failures are diagnostics, not close-result failures. No independent animation timer is created. Native rendering and hit testing still require acceptance.


## Dismissing a confirmation inside a departure guard

Set `DismissWhileNavigationPending = true` on an ordinary dismissible modal which is awaited from a managed presenter's `CanLeaveAsync`. Active user Back/Cancel (keyboard, mouse, system, control or external device) can dismiss that exact top confirmation without joining the command queue that is waiting for its answer. The dismissal reports Back, never approval. The presenter must interpret it as refusal and return false. Programmatic and explicitly addressed commands retain normal admission. No general reentrant navigation or input routing is enabled.

A reservation belongs to the executing command and its guard; duplicate inputs are consumed until the command finishes, including stale dispatcher callbacks. A replaced, hidden-behind-another, or already closed confirmation cannot dismiss a different surface. A successful dismissal consumes the registration; a temporarily covered confirmation can be retried without falling through. The option is inert outside a managed departure guard. It cannot be combined with captured-pointer or navigation-owned modals. The original command continues to own all history, apply, rollback and result completion. Native device tests are still required.
