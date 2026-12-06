# Laveyana.Maui.UI V1 baseline (Stage 00)

English | [Русский](../../ru/history/v1-baseline.md) · [Documentation](../README.md)

The baseline is dated December 5, 2026. Local checks used Release builds on Linux x64 with .NET SDK 10.0.402 and runtime 10.0.13. There were no open PRs in the three repositories at that point.

## Starting revisions

| Repository | `master` | SDK and packages | CI at the baseline |
| --- | --- | --- | --- |
| Laveyana.Maui.UI | [`8c3f48209b3672eec6fd692516f4be5ef38349e7`](https://github.com/ivmu5/Laveyana.Maui.UI/commit/8c3f48209b3672eec6fd692516f4be5ef38349e7) | `global.json` 10.0.400 with `latestFeature`, MAUI Controls 10.0.120, all three UI packages 0.26.12.3 | `Verify` on this SHA passed NUnit on Windows and Ubuntu, consumer builds, and Windows/Android packaging. The automatic release succeeded. [Verify](https://github.com/ivmu5/Laveyana.Maui.UI/actions/runs/47489250799) · [Release](https://github.com/ivmu5/Laveyana.Maui.UI/releases/tag/v0.26.12.3) |
| LavPulse | [`92ecbee93597b00e4391336f900c9e6ff5416029`](https://github.com/ivmu5/LavPulse/commit/92ecbee93597b00e4391336f900c9e6ff5416029) | CI uses SDK 10.0.x for Windows/Android and 10.0.203 for Apple. MAUI Controls 10.0.120 and UI packages 0.26.12.2 by default | No runs were found for this merge commit. The head of PR #243 passed Windows, Android, and Apple builds and the five-zone source integration. [Builds](https://github.com/ivmu5/LavPulse/actions/runs/47486613650) · [Integration](https://github.com/ivmu5/LavPulse/actions/runs/47486613654) |
| LavOSC | [`95c438097f320c6d7b0e326055b9b52d846e99d4`](https://github.com/ivmu5/LavOSC/commit/95c438097f320c6d7b0e326055b9b52d846e99d4) | CI uses SDK 10.0.x. MAUI Controls 10.0.120, modules 0.1.0, and no UI package reference | The Windows workflow is manual. No runs were found on `master`. [Workflow](https://github.com/ivmu5/LavOSC/blob/95c438097f320c6d7b0e326055b9b52d846e99d4/.github/workflows/windows.yml) |

At this baseline, the five-zone Workspace already existed in `UiWorkspaceLayout` and LavPulse. The version in `SharedUi.props` caused ordinary LavPulse builds to use the previous geometry. Five-zone CI sets `EnableFiveZoneWorkspace` and `LaveyanaMauiUiSource` against a pinned UI source revision. Verify changes to the package version as a separate consumer change. [SharedUi.props](https://github.com/ivmu5/LavPulse/blob/92ecbee93597b00e4391336f900c9e6ff5416029/SharedUi.props) · [Five-zone CI](https://github.com/ivmu5/LavPulse/blob/92ecbee93597b00e4391336f900c9e6ff5416029/.github/workflows/five-zone-source.yml)

## Contracts and implementation order at the baseline

| Stages | Owning module | Reuse and acceptance |
| --- | --- | --- |
| 01 | Core | `UseLaveyanaMauiUi` registers theming. Add independent contracts in `Laveyana.Maui.UI.Core` within the existing assembly. Integrate application, session, window, and page scopes explicitly. Verify isolation and shutdown without MAUI. |
| 02–03 | Resources and scheduling | LavPulse has `TrackAnalysisSlots`, `TrackOperationGates`, preparation queues, and separate metadata and cover-art limits. Adapt background operations one at a time and compare delays, cancellation, and results. Audio rendering belongs to `Laveyana.Audio.Playback`. |
| 04–08 | State, collections, entities, transactions, and storage | LavPulse uses `LocalTrackStore` for the catalog and metadata. `PlaybackQueue` owns queue entry identity. Add observability over the existing storage and check duplicate tracks, change consistency, and save failures. General-purpose providers are deferred. |
| 09 | Workspace and window adapters | Retain `UiWorkspaceLayout`, `UiAdaptiveGrid`, `UiRailLayout`, `UiWindowsChrome`, `UiAndroidWindow`, and LavOSC title bar and window commands. Extend geometry and apply placement to existing views. Verify both side-zone arrangements, resizing, and rotation. |
| 10–12 | Navigation, lifecycle, and platform input | Retain `UiTabHost`, `UiVisibilityState`, `WorkspaceBackNavigation` priority in LavPulse, and switching sections through the LavOSC title bar. Introduce history and scopes alongside existing routes. Verify leave confirmation in editors, scroll restoration, focus, and input combinations. |
| 13 | Overlays and notifications | Reuse `UiOverlayBackdrop`, `UiNotificationHost`, and `UiNotificationFlowPolicy`. Connect background jobs through the adapter using the existing completion behavior and compact right rail. Verify closing nested overlays, Back, and repeated completion. |
| 14–15 | Animation, controls, and themes | Retain `UiFrameScheduler`, `UiDisplayFrameClock`, `UiVirtualList`, `UiListQuery`, `UiThemeManager`, design tokens, and system display state. Verify frame caps, visibility, recycled row reset, and existing theme settings. LavPulse DSP and spectrum retain their own fast paths. |
| 16–19 | Integration, diagnostics, and release | Android Showcase demonstrates lists, notifications, palettes, and frame subscriptions. Smoke builds check consumers. Extend the examples as modules stabilize, connect diagnostics to the local LavPulse log, and migrate apps separately. Stage 19 covers manual publication of V1. |

Verify compatibility against existing public types, Smoke builds, and consumers. New Core source ships in the main package and compiles in an independent test project. Stabilize the required contracts before branching dependent systems. Once Core is ready, Workspace and Navigation can proceed alongside Resources and State.

## Local baseline

| Check | Result |
| --- | --- |
| Laveyana.Maui.UI | 45 of 45 NUnit tests, valid TRX, nine version and CI rule tests, and a built portable NuGet package. |
| LavPulse with the package | `Laveyana.Audio.Playback.Checks` passed with 0.26.12.2. Coverage included Back priority, Workspace page state, queue, PCM, analysis, import, and report export. 100,000 geometry calculations took 12.38 ms and allocated 0 managed bytes. |
| LavPulse with five-zone Workspace | The same executable passed with `EnableFiveZoneWorkspace=true` and UI project references at the SHA above. 100,000 calculations took 25.27 ms and allocated 0 managed bytes. |
| LavOSC | `LavOSC.Core`, `LavOSC.Modules.Wheel`, and `LavOSC.Modules.Pedals` built. The app and real input require Windows. |

With SDK 10.0.402, parallel compilation of LavPulse reported `Build FAILED` without diagnostics. A sequential build with `-m:1` and both check runs passed. Each geometry timing comes from one run of its configuration. The recorded library CI confirms Windows and Android builds. Navigation, FPS, extended audio output, underruns, retained memory, and analysis of user tracks require device measurements. At this baseline, five-zone Workspace was available from source and disabled with the default LavPulse package.

Check out the SHAs in the table to reproduce the runs. Execute the UI commands from the library root.

```bash
dotnet test tests/Laveyana.Maui.UI.Tests/Laveyana.Maui.UI.Tests.csproj -c Release -m:1
dotnet pack src/Laveyana.Maui.UI/Laveyana.Maui.UI.csproj -c Release --no-build
```

From the LavPulse root, next to the library checkout.

```bash
ui_source="$(cd ../Laveyana.Maui.UI && pwd)"
checks=tests/Laveyana.Audio.Playback.Checks/Laveyana.Audio.Playback.Checks.csproj
audit_dir="$(mktemp -d)"
dotnet build "$checks" -c Release -m:1 -o "$audit_dir/package"
dotnet "$audit_dir/package/Laveyana.Audio.Playback.Checks.dll"
dotnet build "$checks" -c Release -m:1 -o "$audit_dir/source" \
  -p:EnableFiveZoneWorkspace=true -p:LaveyanaMauiUiSource="$ui_source"
dotnet "$audit_dir/source/Laveyana.Audio.Playback.Checks.dll"
```

From the LavOSC root.

```bash
dotnet build src/LavOSC.Modules.Wheel/LavOSC.Modules.Wheel.csproj -c Release
dotnet build src/LavOSC.Modules.Pedals/LavOSC.Modules.Pedals.csproj -c Release
```

## Synthetic LavPulse workloads

Each scenario ran in three separate processes on AMD EPYC 9V74 with nine available logical CPUs. The table shows the median of the three runs. `stress` processes 60,000 PCM blocks with transitions and seeks as fast as possible. `analysis-memory` analyzes two 120-second synthetic tracks.

| Scenario | Time | Peak RSS | Allocations |
| --- | --- | --- | --- |
| `stress 60000 0 0` | P99 / P99.9 0.024 / 0.090 ms per read | 50.30 MiB | 5.626 B per read |
| `stress 60000 2 1` | P99 / P99.9 0.051 / 0.198 ms per read | 71.13 MiB | 5.971 B per read |
| `analysis-memory 2 standard` | 618.7 ms for two tracks | 48.39 MiB | 6.83 MiB total, 0.46 MiB live managed objects after GC |

The load runs completed 8–11 analyses and 38–51 exports. In each run, 0 of 60,000 blocks exceeded the nominal 21.33 ms budget. PCM SHA-256 matched across the six `stress` runs (`0FC95C175F371F2F98BAE9A039663B413578A34E6A05ACA3001BA6AC265F1D47`). The playback test measured 168 B on the first crossfade block and 0 B on steady-state blocks. Use this Linux baseline when rerunning the same harness with the same SDK and workload. Set Windows and Android thresholds using measurements on target devices.

```bash
bench_dir="$(mktemp -d)"
dotnet build tools/benchmark/LavPulse.Benchmarks.csproj -c Release -m:1 -o "$bench_dir"
bench="$bench_dir/Laveyana.Audio.Playback.Checks.dll"
for run in 1 2 3; do
  dotnet "$bench" stress 60000 0 0
  dotnet "$bench" stress 60000 2 1
  dotnet "$bench" analysis-memory 2 standard
done
```
