# Laveyana.Maui.UI V1 audit

English | [Русский](../../ru/history/v1-audit.md) · [Documentation](../README.md)

## 1. Starting point

The audit started at `ba5bae84197c94661e797aa2a77b3bff4a541aa2` on `fix/v1-s04-resource-optimization`. That tree contains the V1 stages, stabilization S01–S09, and fixes R01–R08. It passed 224 Core, 24 generator, and 141 UI tests locally. All five Verify jobs passed on the R08 head, including inspection of the three NuGet candidates. PR #45 prepared the release. The audited version was `0.26.12.3`.

[Starting commit](https://github.com/ivmu5/Laveyana.Maui.UI/commit/ba5bae84197c94661e797aa2a77b3bff4a541aa2) ·
[R08](https://github.com/ivmu5/Laveyana.Maui.UI/pull/53) ·
[R08 Verify](https://github.com/ivmu5/Laveyana.Maui.UI/actions/runs/47665912581) ·
[Release preparation](https://github.com/ivmu5/Laveyana.Maui.UI/pull/45)

## 2. Verification coverage

| Subsystem | Checks |
| --- | --- |
| Core, DI, and lifecycle | Independent scopes, tree shutdown, in-flight scope factory, repeated shutdown joins, and isolation between sibling scopes. |
| Navigation, input, and pages | Transition apply and rollback, history, typed results, direct cancellation, the active scope path, and cleanup of a rejected presentation. Keyboard, mouse, and Android Back were reviewed in source and build checks. |
| Workspace, overlay, and focus | View ownership, preserving the active page, responsive profiles, section composition, nested overlay dismissal, and focus restoration as exercised by portable tests. |
| Observable State and transactions | Owner context, snapshots, dependencies, revision publication, rollback on rejected validation, and committed state after observer exceptions. |
| Generator | Roslyn compilation, inheritance across assemblies, incremental output, invalid declarations, nullable and generic models, and a packaged consumer with trimming and NativeAOT. |
| Collections | Occurrence identity, duplicates, preserved snapshots, stable order, local and bulk changes, and page-size comparison. |
| EntityStore and persistence | Strong retention of dirty entities, leases, release on clock failure, stale acknowledgements, concurrent flushes, and edits during save. |
| Resources and jobs | Permit budgets, priority changes, queued cancellation, pause, resource return, and shutdown. |
| Notifications and frames | Split flow, expiration, compact results, groups, accumulation, formatting allocations, simulated 30/60/90/120 FPS, and pausing. |
| Controls, themes, and diagnostics | Numeric normalization and decimal separators, list scrolling, window themes, the bounded local diagnostic buffer, and export format. |
| Public contracts | Signatures from three packages, separate generator runtime types, and portable and platform compile checks. |

These are targeted static and automated checks. Native gestures, rendering, focus restoration, and window interaction still require device verification.

## 3–5. Findings, causes, and fixes

| Priority | Cause and effect | Fix |
| --- | --- | --- |
| P0 | A scope factory or a scoped service's `DisposeAsync` could await a scope whose shutdown was waiting for that callback. | Reject cyclic joins at `DisposeAsync`. `RequestStop` begins shutdown and returns control. [PR #55](https://github.com/ivmu5/Laveyana.Maui.UI/pull/55) |
| P1 | Navigation could publish a page and history between the cancellation signal and its propagation through a linked token. | Check caller and owner cancellation directly. Roll back the applied presentation before publishing history. [PR #54](https://github.com/ivmu5/Laveyana.Maui.UI/pull/54) |
| P1 | Rejecting one returned view could interrupt ownership registration for the remaining sections of the same page. Those views could miss `Dispose`. | Collect the unattached views before validation and release owned views on rejection. External parents keep their views. [PR #55](https://github.com/ivmu5/Laveyana.Maui.UI/pull/55) |
| P1 | A `TimeProvider` failure during lease disposal left the entity permanently pinned in the EntityStore. | Release the lease using the last successful timestamp when the clock fails. [PR #55](https://github.com/ivmu5/Laveyana.Maui.UI/pull/55) |
| P2 | An accumulating card allocated a `StringBuilder` buffer and copied the entire preview into a string on each event. | Write the preview directly into the output string. The existing priority, count, recent lines, timer, and positioning rules still apply. [PR #56](https://github.com/ivmu5/Laveyana.Maui.UI/pull/56) |

The first CI run for PR #55 exposed a section test that failed while registering the view, before handing it to the presenter. The corrected test parents the view after registration. It checks the presenter's rejection, cleanup of the other views, and preservation of the active page.

## 6–7. Architecture and public API

`UiScope.RequestStop()` is public. The external scope owner awaits `DisposeAsync`. A factory or a scoped service's disposal handler uses `RequestStop` when closing the scope depends on its return. Callbacks registered on `Stopping` should also return promptly.

Cancellation can call `IUiNavigationActivation.RollbackAsync` after apply starts. The operation commits immediately before snapshot publication. The typed result follows the same boundary.

The fourth pass exports `api-surface.json` from the inspected archives. It contains platform targets, signatures, parameters, constraints, and attributes. `GeneratorContracts` holds the types in `Laveyana.Maui.UI.State.Generated`. The snapshot describes metadata at a specific commit for comparison with later builds. Consumer tests exercise behavioral compatibility.

The fourth pass recorded 256 public types and three generator runtime types.

[Export instructions](../maintainers/v1-release-readiness.md) · [API export](https://github.com/ivmu5/Laveyana.Maui.UI/actions/runs/47669784134/artifacts/15996422289) · [PR #57](https://github.com/ivmu5/Laveyana.Maui.UI/pull/57)

Automatically computing values from collection membership remains open. Models and collections publish separate revisions. A combined guarantee requires checking the collection revision during RAM transaction preparation, recomputing dependent values before publication, and coordinating subscriptions when a collection is replaced. Listening to `CollectionChanged` after commit can expose an interval with inconsistent snapshots.

## 8. Regression tests

The first pass delayed linked cancellation in four cases covering standalone and managed navigation during preparation and apply. The second added five scenarios for DI self-joins, rejected pages, and clock failures during lease disposal. The third checked 1, 10, 1,000, and 10,000 events in one card, its limits and lifetime, and equivalent formatted text.

The fifth pass repeated the delayed-cancellation and two-window integration cases five times each. It also checked that cancelling the apply step when completing a typed result preserves the open session for retry. The Stress suite continues to exercise entity retention, concurrent flushes, batches, permits, and frames.

## 9. CI results

| Pass | Verified head | Verify |
| --- | --- | --- |
| Correctness | `f885f3a` | [5 of 5](https://github.com/ivmu5/Laveyana.Maui.UI/actions/runs/47667273529) |
| Reliability | `c2e2243` | [5 of 5](https://github.com/ivmu5/Laveyana.Maui.UI/actions/runs/47668857493) |
| Performance | `7c8fcea` | [5 of 5](https://github.com/ivmu5/Laveyana.Maui.UI/actions/runs/47669321989) |
| API inventory | `2cbb885` | [5 of 5](https://github.com/ivmu5/Laveyana.Maui.UI/actions/runs/47669784134) |
| Final verification | `0be1d8f` | [5 of 5](https://github.com/ivmu5/Laveyana.Maui.UI/actions/runs/47670250696) |

The final run passed 404 tests on each host OS. Verify includes NUnit on Windows and Linux, WinUI and Android Showcase builds, inspection of the three archives, and the Linux packaged consumer with trimming and NativeAOT. [PR #58](https://github.com/ivmu5/Laveyana.Maui.UI/pull/58)

## 10. Measurements

The formatting test measures identical previews of 32 lines with 256 characters each through `GC.GetAllocatedBytesForCurrentThread`. Over 1,000 renders, the new implementation allocated less than 70% of the `StringBuilder` implementation on both CI hosts. The measurement covers managed formatting allocations. MAUI layout, GPU work, and actual scrolling require separate measurement.

The local microbenchmark varied only the page size in `ProjectionEntries<int>` with .NET 10.0.404 on Linux x64. Three trials used matching pseudorandom positions per case. The tables report the median P50 over the trials and mean bytes per operation. The mixed batch consists of 16 operations. Rebuild starts from an existing flat array.

| Entries | Short move, 256 | Long move, 256 | Mixed batch, 256 | Rebuild, 256 |
| ---: | ---: | ---: | ---: | ---: |
| 100 | 0.1 µs / 3,288 B | 0.1 µs / 3,288 B | 2.8 µs / 52,864 B | <0.1 µs / 64 B |
| 1,000 | 0.3 µs / 8,253 B | 1.4 µs / 31,737 B | 16.3 µs / 368,479 B | 1.1 µs / 32,184 B |
| 10,000 | 0.4 µs / 8,759 B | 10.5 µs / 248,361 B | 141.8 µs / 2,809,431 B | 12.4 µs / 321,336 B |
| 100,000 | 0.9 µs / 11,605 B | 124.0 µs / 2,376,376 B | 2,328.4 µs / 27,177,090 B | 184.3 µs / 3,212,568 B |

| Page size at 100,000 entries | Short move | Long move | Mixed batch | Rebuild |
| ---: | ---: | ---: | ---: | ---: |
| 64 | 1.1 µs / 14,846 B | 143.9 µs / 2,400,436 B | 2,591.8 µs / 27,490,163 B | 190.1 µs / 3,250,072 B |
| 128 | 0.6 µs / 10,624 B | 152.3 µs / 2,382,179 B | 2,529.9 µs / 27,256,846 B | 193.9 µs / 3,225,080 B |
| 256 | 0.9 µs / 11,605 B | 124.0 µs / 2,376,376 B | 2,328.4 µs / 27,177,090 B | 184.3 µs / 3,212,568 B |
| 512 | 0.9 µs / 18,169 B | 117.2 µs / 2,378,323 B | 2,134.5 µs / 27,209,558 B | 166.7 µs / 3,206,328 B |
| 1,024 | 1.9 µs / 33,702 B | 128.2 µs / 2,393,171 B | 2,079.1 µs / 27,381,522 B | 172.2 µs / 3,203,192 B |

The page size remains 256. Short moves allocated less with 128, and some long and mixed edits were faster with 512 or 1,024. Choose a size using representative workload profiles. This benchmark measures a single array and excludes filters, sorting, position table repairs, and native rendering. Application P95 and P99 are outside this report.

## 11. Consumers

| App | Observation |
| --- | --- |
| LavPulse | At `92ecbee`, the default build used UI `0.26.12.2`. Five-zone Workspace can be enabled in a source build. Draft #244 holds the pending separate integration. |
| LavOSC | At `95c4380`, the Windows project used its own UI and MAUI packages with no UI toolkit package references. The review covered source and dependencies. |

[LavPulse configuration](https://github.com/ivmu5/LavPulse/blob/92ecbee93597b00e4391336f900c9e6ff5416029/SharedUi.props) ·
[LavPulse draft](https://github.com/ivmu5/LavPulse/pull/244) ·
[LavOSC project](https://github.com/ivmu5/LavOSC/blob/95c438097f320c6d7b0e326055b9b52d446e99d4/src/LavOSC/LavOSC.csproj)

## 12–13. Outstanding checks

- Verify Predictive Back, mouse input, focus restoration, DPI, resizing, minimizing, and resuming on devices.
- Measure native CPU, GPU, memory, GC, frame times, and sustained application workloads on Windows and Android. The simulated tests cover callback delivery.
- LavPulse audio callbacks, LavOSC USB/OSC input, and application migrations were deferred.
- Collection-dependent computed properties need a separate architecture decision.
- The local environment disconnected during the second pass. GitHub Actions ran the remaining verification.

## 14. Before releasing V1

Retain the accepted API snapshot with its verification records, check the integrated history, and run device acceptance. The audit used source version `0.26.12.3`. V1 publication and application migrations were deferred.

[Device scenarios](../maintainers/v1-stress-device-verification.md) ·
[V1 readiness](../maintainers/v1-release-readiness.md)

## 15. PRs and commits

| Pass | PR | Commit |
| --- | --- | --- |
| Correctness | [#54](https://github.com/ivmu5/Laveyana.Maui.UI/pull/54) | `f885f3a` |
| Concurrency and lifecycle | [#55](https://github.com/ivmu5/Laveyana.Maui.UI/pull/55) | `25e93fa`, corrected test in `c2e2243` |
| Performance | [#56](https://github.com/ivmu5/Laveyana.Maui.UI/pull/56) | `7c8fcea` |
| Public contracts | [#57](https://github.com/ivmu5/Laveyana.Maui.UI/pull/57) | `2cbb885` |
| Final verification | [#58](https://github.com/ivmu5/Laveyana.Maui.UI/pull/58) | `0be1d8f` |
