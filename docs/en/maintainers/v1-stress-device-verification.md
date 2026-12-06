# S08 – Stress and physical-device verification

English | [Русский](../../ru/maintainers/v1-stress-device-verification.md) · [Documentation](../README.md)

## Automated stress suite

The existing Windows/Linux NUnit jobs include the new Stress category. Run the
same workloads in Release locally (no MAUI workload needed for the portable tests):

```sh
dotnet test tests/Laveyana.Maui.UI.Core.Tests/Laveyana.Maui.UI.Core.Tests.csproj -c Release --filter TestCategory=Stress --logger "trx;LogFileName=core-stress.trx" --results-directory artifacts/stress
dotnet test tests/Laveyana.Maui.UI.Tests/Laveyana.Maui.UI.Tests.csproj -c Release --filter TestCategory=Stress --logger "trx;LogFileName=ui-stress.trx" --results-directory artifacts/stress
```

| Workload | Acceptance |
| --- | --- |
| 1,024 jobs, 16 bounded admission rounds, 256 cancelled | No cancelled callback runs; each successful callback runs once; no resource or job remains; active count respects stable profile. |
| 128 tracked entities, 4 rounds, queue 8, batch 4 | In-flight older confirmation cannot clear newer edits; failure retains dirty entries; concurrent flush callers drain latest values, no dirty pins remain. |
| 100,000 items, 2 views, 64 edits | Stable full-LINQ equivalence, 1 predicate/changed item, bounded comparisons, no view callbacks after disposal. |
| 120 page instances with cache 4 and history 12 | At most 5 retained contexts; inactive section detached; hidden activity suspended; trim releases inactive views; all owned resources disposed once. |
| 120,000 synthetic display ticks, 20 generations | Correct delivery counts at 120/30 simulated Hz, stale callbacks ignored, source stops once per generation, zero failures. |

These are bounded regression workloads, not throughput or physical FPS guarantees.
Record the timing and allocation samples from TRX output. No wall-clock speed or
GC allocation limit is enforced on shared CI runners; correctness is mandatory.
The scheduler test has a finite cancellation deadline; user callbacks in the test
are cooperative. Run five repetitions for release acceptance and retain all TRX,
including failures. Do not equate disposal counts with a complete leak proof.

## Device runbook (manual, not performed by CI)

Record SHA, package version, build configuration, device model, OS/runtime,
display refresh rate, power/thermal mode, dataset size, and test duration. Compare
against a pinned baseline on the same hardware and settings.

| Scenario | Windows | Android | Required observations |
| --- | --- | --- | --- |
| Showcase navigation and resize | 50 resizes, Alt arrows, X1/X2, Escape, fullscreen | 50 rotations, system Back, cancelled predictive Back, hardware Escape if available | Correct history, no double navigation, no stale sections or focus loss regressions. |
| Library scroll and filtering | 100k synthetic entries, rapid search and rank changes | Same where memory permits; record reduced dataset if necessary | Stable occurrence IDs, selection and scroll; frame times, allocations and retained heap. |
| Background work | Analyze/import/export while interacting | Same, include background/foreground transitions | No unbounded queue growth; cancellation, priority changes, correct progress and latest saved revision. |
| Frame cadence | Native display at supported 60/120 Hz | Supported 60/90/120 Hz | Frame interval median/P95/P99, missed frames, CPU, display rate; hidden window/section stops managed visual work. |
| Lifecycle and soak | 60 minutes repeated navigation, overlays, resizing | 60 minutes incl rotations and screen off/on | Managed heap after warmup and end, RSS/private bytes, GC counts, live view/handler counts, no crash. |
| Persistence interruption | Simulated provider failure, cancellation, app shutdown | Same incl activity recreation | Explicit drain result, no falsely confirmed writes; RAM-only data is not crash-durable. |
| LavPulse playback integration | Playback + analysis + report export | Playback + analysis + report export | PCM underruns, audio callback P99, UI frame times, CPU/RAM/I/O. Compare baseline; keep realtime audio outside scheduler. |
| LavOSC integration | Continuous OSC input plus UI/navigation | Same supported platform | Packet loss/latency distribution and UI responsiveness; record input rate. |

For a nominal 120 Hz display the frame interval is 8.33 ms (60 Hz: 16.67 ms);
these are frame budgets, not established application performance. Collect actual
trace data rather than inferring FPS from a timer. Use Visual Studio profiling,
dotnet-counters/dotnet-trace where supported, Windows Performance Recorder, and
Android Perfetto/adb for device-level observations. Avoid collecting user media or
other personal data in reports; use synthetic or explicitly supplied test data.

## Release evidence template

- Commit SHA / package versions:
- Machine/device / OS / runtime / refresh:
- Dataset and scenario:
- Baseline vs candidate:
- CI TRX paths and test totals:
- Allocation, CPU, memory, frame-time and audio/OSC metrics:
- Reproducible failures / logs:
- Not run / limitations:
- Verdict and blocking issues:

Physical acceptance is outstanding until actual device reports are available.
CI build/pack checks and portable tests do not substitute for native handler,
display or audio/OSC testing.
