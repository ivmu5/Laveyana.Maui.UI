# V1 release preparation (S09) — not a release

The stabilization stack prepares the V1 API. This branch is a review candidate,
not a published release. The version in Directory.Build.props remains unchanged.
CI packages use the current source version only for inspection; do not install or
distribute them as if they were the previously published package. Assign the actual
V1 version in a separate, explicitly authorized version PR.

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
S01, S05 and S07 tightened ownership, rollback and Escape behavior. See the migration
notes and individual stage documents for those changes.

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
- [ ] Review the public contract and exported signatures, update examples and migration
  notes for any additional API change. No binary API freeze is claimed yet.
- [ ] Check the full integration ancestry before opening a final integration PR to
  master. Do not delete the stacked branches until their content is accounted for.
- [ ] Verify Trusted Publishing policies for all three IDs and the nuget-release
  environment. Require explicit human authorization for a new version/tag/release.
- [ ] Only after separate approval assign the version, publish the GitHub Release
  and verify all three NuGet packages. See [publishing](publishing.ru.md).

CI preparation is read-only with respect to publishing. The automatic-release
workflow is removed; only an explicit published GitHub Release triggers the
publisher on the integrated branch. Until this change is integrated, the old
master workflow is still active; do not merge a version bump into old master.
No tag, GitHub Release, NuGet push, version increment or master merge is part of S09.

## Remaining scope

No SQLite implementation, server sync/outbox, durable multi-entity persistence,
automatic collection-member persistence, arbitrary inline visual slot hosts,
or per-section alternate presentation factories. Physical performance and
consumer migration acceptance are outstanding. Generator collection-dependent
computed composition remains an explicit follow-up, not a completed AUD-13 item.
