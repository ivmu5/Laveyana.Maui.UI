# V1 release preparation (S09)

English | [Русский](../../ru/maintainers/v1-release-readiness.md) · [Documentation](../README.md)

V1 source is integrated into `master`. CI uses the source version for package
inspection. Install a published package or build from a pinned source revision.
Assign the V1 version in a separate approved PR.

## Public contracts to preserve in V1

| Area | Main public contracts | Compatibility review |
| --- | --- | --- |
| Core | UiScope, UiKey, UiResult, IUiDispatcher, UiLifetime | Scope cancellation, explicit ownership, deterministic disposal |
| Resources and jobs | UiResourceCoordinator, UiJobScheduler, UiJobContext, UiJobHandle | Cooperative permits and checkpoints, RequestStop vs external join |
| State | ObservableObject / Observable / Computed attributes, IObservableState, UiStateOwner, typed keys, snapshots | Owner initialization, explicit interface and convenience extensions, rollback before commit |
| Collections and entities | UiObservableCollection, UiCollectionView, EntityStore, UiRamContext, UiQueuedEntitySaver | Occurrence identity, dirty tickets, bounded queue, source-key dependencies |
| Workspace | UiWorkspaceBuilder, UiWorkspacePageOptions, UiWorkspacePageLayout, typed slots | Validate layouts, page-owned view retention, native title side effects |
| Navigation and lifecycle | UiNavigationScope, UiPageDefinition, UiPageContext, UiPageRetentionPolicy | History, leave guards, captured dependencies, per-section activities |
| Input, overlays and notifications | UiInputRouter, UiInputRequest, UiNotificationHost, UiJobNotificationAdapter | Back vs Cancel, gestures, bounded job cards and explicit capacity rejection |
| Rendering and diagnostics | UiFrameScheduler, UiAnimationCoordinator, UiDiagnosticBuffer | Visibility, frame fault isolation, bounded metadata export |

Verify exports a machine-readable API inventory from the three inspected
candidate archives. Download the `candidate-api-surface` artifact for the
accepted commit and retain its `api-surface.json` for comparison. The inventory
records each target framework, exported types, base types, interfaces, signatures,
access modifiers, generic constraints, optional parameter defaults and metadata
attributes. The `GeneratorContracts` section holds the exported runtime types in
`Laveyana.Maui.UI.State.Generated` that generated code uses. The same candidate
archives feed the package inspection and the inventory.

To reproduce the inventory from the verified archives, put the three packages
under `artifacts/candidate` and run the exporter from the repository root.

```sh
dotnet run --project tools/ApiSnapshot/ApiSnapshot.csproj -c Release -- artifacts/candidate artifacts/api-surface.json "$(git rev-parse HEAD)"
```

Compare matching assemblies and target frameworks between snapshots. Use the
packaged managed, trimmed and AOT consumer and platform compile smokes to exercise
compatibility with the retained contract. The inventory describes metadata.
Runtime behavior and existing consumer integration still require their own checks.
S01, S05 and S07 tightened ownership, rollback, and Escape behavior.
[Migration guide](../getting-started/migration.md)

Concrete generated models can use CaptureSnapshot(), BeginUpdate(), Subscribe()
and GetRevision() via UiObservableStateExtensions in the State namespace; these
delegate to IObservableState rather than introduce another state runtime.
Collection membership is still a separate revision stream. Automatic computed
dependencies on collection Count or nested object state are not implemented.
Use explicit collection subscriptions and source dependencies.

The diagnostic buffer now reports OverwrittenCount and an additive "overwritten"
field in schema 1 exports. Clear resets the counter; disabled and invalid samples
are not counted as overwritten. Job cards expose ActiveCount and
RejectedTrackingAttempts. A full adapter does not cancel the job or enqueue an
unbounded list: the application decides whether to retry tracking, aggregate
progress or present an independent summary. These counters do not imply continuous
telemetry, crash reporting or automatic upload.

## Before authorizing V1

- [ ] Verify on the final integrated commit, including candidate archive inspection.
- [ ] Run Extended Regression, retain all five UI and Core TRX repetitions.
- [ ] Verify native Windows/Android behavior and resource/FPS/heap reports using the
  [device runbook](v1-stress-device-verification.md).
- [ ] Check LavPulse and LavOSC against the exact integrated source or local packages;
  default published-package mode must remain usable until the actual release.
- [ ] Review the public contracts and exported signatures. Update the examples and migration guide for any API changes.
- [ ] Verify the integrated history before deleting branches.
- [ ] Verify Trusted Publishing policies for the three IDs and the `nuget-release` environment.
- [ ] After approval, assign the version, merge after readiness checks, and verify the automatically created GitHub Release and all three NuGet packages. [Publishing](publishing.md)

Verify inspects candidate packages. Successful Verify on the latest master commit triggers publication if the source version has no release tag. Manual release and retry remain supported. [V1 integration](https://github.com/ivmu5/Laveyana.Maui.UI/pull/60)

## Remaining scope

SQLite, server sync and outbox, durable multi-entity writes, automatic collection
membership persistence, arbitrary inline slot hosts, and alternate view factories
per section are outside V1. Native performance and consumer migration require
acceptance. Generator dependencies on collection membership remain open.
