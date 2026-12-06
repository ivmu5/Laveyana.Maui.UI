# V1 integration and diagnostics

English | [Русский](../../ru/getting-started/v1-integration.md) · [Documentation](../README.md)

The Android [Showcase](../../../examples/Laveyana.Maui.UI.Showcase/Laveyana.Maui.UI.Showcase.csproj) starts with standalone controls. Select **Workspace** to try five-zone layout, navigation, a shared job scheduler and coordinated frames. **Another window** in the **Actions** menu opens a second workspace. The windows share the model with the count of completed jobs and the last chosen value. Navigation history, overlays, rendering and cancellation of window-owned jobs follow each window separately.

Try **Choose a value** and the system Back gesture. Start a sample job, minimize its notification, and wait for its result. Rotate the device or resize a window with both a notification and a menu visible. The final card returns to the operation rail. A hidden page stops its tracked frame subscription.

## Diagnostics

Apps can call `services.AddLaveyanaDiagnosticBuffer(capacity: 256, enabled: false)` during configuration. Set `Enabled` when the user requests collection. `UiDiagnostics.TryWriteMetric` accepts a numeric value with stable subsystem and metric identifiers. The buffer retains the latest samples and exports JSON to a stream supplied by the app. It records error presence with a Boolean. Keep user data out of identifiers.

The Showcase toggle enables collection. **Export diagnostics** samples queue load, page retention, visual activity, navigation revision and frame delivery, then creates a JSON file in the local app cache. The frame counters describe callback delivery. Device measurements are needed to measure presentation latency, dropped frames and power.

## Verification

The Verify workflow runs the portable and UI suites on Linux and Windows, compiles consumers on Windows and Android, and builds the Android Showcase. Its package smoke runs the same packaged APIs with managed execution, trimming and NativeAOT.

Before a platform release, run the workspace scenarios on that platform and verify input, focus restoration, rotation or resize, and visibility transitions. Device checks also cover screen readers, large system text and frame timing under concurrent jobs.
