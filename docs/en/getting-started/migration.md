# Integrating applications

English | [Русский](../../ru/getting-started/migration.md) · [Documentation](../README.md)

1. Add a `PackageReference` to `Laveyana.Maui.UI`. Reference the Windows package only for a Windows target.
2. Use `UiThemeManager` or local `ResourceDictionary` instances with its keys. Convert UI preferences while retaining the domain settings format.
3. Move shared buttons, text, cards, numeric fields, and palettes to `Ui` and `UiDesignTokens`.
4. Verify gestures, navigation, accessibility, DPI, themes, and settings restoration.
5. `UiVirtualList` assumes a fixed row height. Test any replacement for an application-specific list.
6. Verify F11, drag regions, and size restoration before attaching Windows chrome. Use a single title bar per window.

## Upgrading to 0.26.11.2

The default preset is now `UiPalettePreset.Laveyana`. The additional green-blue palette is `UiPalettePreset.Mint`. The earlier enum names were deliberately removed from the source API. Numeric values 0–4 and RGB colors were retained, preserving numeric `Preferences`. Applications that serialize enum names need to migrate their stored strings. Update preset references and the package version together.

Keep the application ID, `Preferences` keys, and data paths during migration. The consuming application owns platform permissions and domain models.

## Migrating to V1

The first stable V1 release is `1.26.12.1`. Build unreleased revisions through project references or a separate local feed, rather than treating a CI candidate with the same version as an already published package as interchangeable. Keep a known-good published-package build until the new package and application behavior are verified.

- S01. Create observable models, collections, and RAM transactions on their owner. For background loads, read the DTO and construct the model using `UiStateOwner.CreateAsync`. Initialize the snapshot on the owner before passing it to background work. Pass captured data when crossing threads.
- S02. From a job, request cancellation or shutdown using `RequestCancellation` or `RequestStop`. The external owner awaits `CancelAsync` or `DisposeAsync` as appropriate.
- S03 and R02. Enable automatic saving with `TrackObservableChanges` and `snapshotSelector`. Manual `MarkDirty` remains available. Persist collection membership explicitly. Quiesce producers, join the automatic loop, and call `FlushAndCloseAsync` before disposing the DI scope. Default `DisposeAsync` rejects unsaved tickets. Use `ClosePolicy = UiEntityClosePolicy.Discard` for intentionally temporary RAM-only data. Drain the store before closing the scope because DI disposal failure does not reopen it.
- S04. Use `ForEachAsync` for independent units of CPU work and checkpoints for budget changes. Keep the LavPulse audio callback independent of scheduler permits.
- S05. Declare dependencies for pure filters and comparers. Call `Refresh` when external settings change. A commit preparation failure rolls back the edit. Initialize `init`-only properties outside deferred updates.
- S06. Sections belong to the page. Declare captured `State`, `ViewModel`, and `View` dependencies and attach visual activities to their slots. The native title is updated separately after layout commit.
- S07. Escape defaults to `Back`. Explicit `Cancel` retains its behavior. Review input handlers and account for `Gesture` in `UiInputRequest` equality. Use `LastFrameError` and frame counters to inspect rendering errors.
- S09. Extensions in the `State` namespace expose `CaptureSnapshot`, `BeginUpdate`, `Subscribe`, and `GetRevision` on concrete generated models. A full notification host leaves the job running. Handle `false` from `TryTrack` and aggregate progress when appropriate.

For LavPulse, check uninterrupted audio, track analysis, the library, queue persistence, adaptive layout, and the master spectrum. For LavOSC, check continuous OSC delivery and decoupling of modules from rendering. Perform consumer acceptance on the exact candidate SHA. [V1 readiness](../maintainers/v1-release-readiness.md) · [Device verification](../maintainers/v1-stress-device-verification.md)

## Workspace ownership changes in 1.26.12.2

The 1.26.12.2 source adds three optional APIs. Check actual NuGet availability before switching from the previous package.

- `UiWorkspaceFactory.AttachOwned` transfers an existing window scope, with explicit shutdown by the application.
- `UiWorkspaceFactory.AttachOwnedIn` embeds the workspace in an existing empty ContentView in the window's page, preserving the application shell.
- `UiWorkspaceWindow.AdoptNotifications` transfers an existing host without recreating cards or changing its display clock and surface.

Existing `Attach` and `UseNotifications` entry points remain available. An application adopting a scope must join its own work before awaiting workspace disposal and then release its parent scope. Do not separately dispose transferred resources. See [workspace shutdown](../workspace/v1-workspace-shutdown.md) for precise lifetime rules. Compilation and package verification do not establish native focus, resize, input or rendering parity.

## Stabilization in 1.26.12.3

This version incorporates the six code fixes from the [ten-pass audit of 1.26.12.2](../history/v1.26.12.2-audit.md). Existing public signatures remain unchanged. Upgrade the shared package and both applicable platform adapters together, after verifying the package is available. The second attachment of an already claimed window scope is now rejected; allocate one scope per workspace. Notification attachment failure rolls back attached visuals, and nested external frame ticks are ignored. Input routing keeps a stable ordered snapshot until registrations change. A successful save acknowledgement is accepted even if the optional retention clock fails. Numeric accessibility descriptions follow the UI culture (Russian or English fallback). Native focus, gestures, display timing and device performance still require the documented acceptance checks.


## Native input and overlay options in 1.26.12.4

Update all applicable packages together after verifying NuGet availability. Existing calls keep their defaults. Windows consumers may opt into `UiWindowsInputAdapter.Attach(window, router, useNativeMouseMessages: true)`; inspect `UsesNativeMouseMessages` for fallback. Context menus may specify `UiOverlayOptions.AnchorPoint` in workspace-root DIP coordinates, instead of an element anchor. Set `UiOverlayHost.ModalBackdropOpacity` on the owner dispatcher to update the shared dimming scrim. See [input and rendering](../workspace/v1-input-rendering.md) for native limitations and acceptance checks.


## Adaptive and captured-pointer overlays in 1.26.12.5

Update all applicable packages together after checking NuGet availability. Existing overlays retain their placement and input behavior. Opt into `UiOverlayPlacementMode.AdaptiveBottomSheet` for responsive sheets, or use `BackNavigationScope` to delegate modal Back to the exact active scope. For an already-started native gesture, `PointerCaptureOwner` selects the exclusive visual-only overlay with routed input blocking; the caller owns native capture and must forward movement, release and cancellation. This last mode is not a keyboard/accessibility modal. See [input and rendering](../workspace/v1-input-rendering.md) for mutually exclusive options and required native acceptance checks.


## Exit transitions and pending departure confirmations in 1.26.12.6

The unified candidate also includes independent visual-only exit transitions and exact pending-guard dismissal. Exit fades are opt-in through `ExitFadeSeconds` and an existing owner-thread clock configured with `ConfigureExitFrames`. Logical dismissal remains synchronous; do not retain the live editor for animation. For a cancellable confirmation awaited from a managed departure guard, `DismissWhileNavigationPending` allows user Back/Cancel to close the exact confirmation without submitting another history command. Interpret Back as refusal. No general reentrant navigation is enabled. Both features default off. See [input and rendering](../workspace/v1-input-rendering.md) for lifecycle and native acceptance constraints. This candidate includes the adaptive and captured-pointer changes prepared for 1.26.12.5; consumers need not install the intermediate version first.

## Notification batches and theme resource keys in 1.26.12.7

Upgrade all applicable packages together. `UiNotificationHost.TryAppendNotificationBatch` accepts a batch of recent display lines and the total event count, updating one existing or newly admitted card once. The preview remains bounded; omitted lines contribute to the count. The existing single-event API remains available. See [notification capacity](../controls/v1-notification-capacity.md). Built-in theme resource keys are reused across lookups while resource values remain window-scoped. Failed theme attachment releases the system subscription so attachment can be retried. See [windowing](windowing.md). No consumer changes are required for existing calls. Verify native notification placement, animation and theme behavior on target devices.
