# Early build and release verification

English | [Русский](../../ru/history/verification.md) · [Documentation](../README.md)

These notes record the November 2026 verification. Use the [current publishing guide](../maintainers/publishing.md) for the active workflow.

## Automatic release failure on November 23, 2026 (45185999899)

After `Verify` succeeded and the merged PR was checked, the `Create GitHub Release` job failed with `fatal: not a git repository`. The job had no `actions/checkout` step, so `gh release create` could not identify the repository.

The fix added `actions/checkout@v4` at the exact verified SHA, along with `GH_REPO` containing the repository name. `tools/check_workflows.py` and its regression tests gained a check for checkout before `gh release create`.

The `v0.26.11.1` release and tag were still absent when the fix was made. At that time, the automatic release for the same version could be retried after merge. PR and post-merge checks were required.

---

## Automatic publishing fix on November 23, 2026

`Automatic Release` run [45183107051](https://github.com/ivmu5/Laveyana.Maui.UI/actions/runs/45183107051) stopped at `actions/checkout` with `fatal: invalid refspec '+refs/heads/${ github.event.workflow_run.head_sha }*'`.

The `automatic-release.yml` and `publish-nuget.yml` files used the literal `${ github.* }` where GitHub Actions expected the expression syntax `${{ github.* }}`. The fix updated all such expressions in both workflows.

`tools/check_workflows.py` gained a dedicated check for malformed GitHub Actions expressions. `tools/test_workflow_syntax.py` gained regression coverage. Earlier YAML validation had passed despite the incorrect expressions.

At that point, merging the fix would trigger Verify on `master` and then Automatic Release. The failure occurred before a GitHub Release or NuGet publication.

---

## Versioning and Verify rerun on November 23, 2026

The Verify rerun for PR #1 passed Windows WinUI + NuGet smoke and NUnit on Ubuntu. The Windows test report step failed with Python `UnicodeEncodeError: 'charmap'` when printing Cyrillic. `tools/check_trx.py` was changed to use UTF-8 for stdout and stderr. The fix still needed a CI run at that point.

The version changed to `0.26.11.1` under `v.YY.MM.vv`. Release checks began validating four numeric components and normalizing the month in the NuGet archive name. Run `python tools/check_version.py` for the strict version check.

---

## GitHub Actions verification on November 23, 2026

Verify #1 (45168313025) exposed two independent CI setup problems.

1. NUnit projects inherited `GenerateDocumentationFile=true` with `TreatWarningsAsErrors=true`. Undocumented fixture classes and methods raised `CS1591` before test execution. Test projects turned off XML documentation. Published libraries retained it.
2. Smoke used global `-p:TargetFramework=...`, which propagated to `ProjectReference` builds and could change the portable `Laveyana.Maui.UI` target. The Windows build failed with `MSB4086` because `TargetPlatformMinVersion` was undefined. Smoke gained a separate `SmokeTargetFramework` property and its own minimum Windows version.

The earlier jobs stopped before running NUnit. The changes required a fresh Verify run and release-workflow verification.

---

## Compilation fixes for 0.1.0-alpha.3

November 23, 2026.

A Visual Studio report showed two `CS0121` errors at `UiAdaptiveGrid.cs:92-93`. `Grid.SetColumn` and `Grid.SetRow` both accept overloads for `BindableObject` and `IView`. A `Microsoft.Maui.Controls.View` matches both, so the compiler could not choose an overload.

The fix uses the `(BindableObject)` cast and the explicit `Grid` type, as in `Grid.SetColumn((BindableObject)_cards[i], i % next)`. The same choice was made in `UiFluentExtensions`, `UiNumberInput`, `Ui`, and `UiTabHost`.

`CS0006` in `Laveyana.Maui.UI.Windows` followed the missing `Laveyana.Maui.UI.dll` after the core library build failed. If the error persisted after a successful core build, the build path and project reference needed separate investigation.

The fixes were applied and reviewed statically. `dotnet build` and `dotnet test` had not run because the .NET SDK was unavailable. Package publication required a successful CI run.

---

## Follow-up verification for 0.1.0-alpha.2

November 23, 2026.

### Starting point

The review used `0.1.0-alpha.1` source and a Visual Studio compilation report with 89 diagnostics, including 20 errors and 69 warnings.

| Diagnostic | Count | Cause | Change |
| --- | ---: | --- | --- |
| `CS0119` | 1 | `Ui.Button` shadowed the type in `Button.TextColorProperty` | Qualified `Microsoft.Maui.Controls.Button` |
| `CS0311` | 1 | `Laveyana.Maui.UI.Layout` shadowed the MAUI `Layout` type | Qualified `Microsoft.Maui.Controls.Layout` |
| `CS1501` | 3 | `UiNumberInput` used nonexistent `Grid.Add(child, index)` overloads | Assigned columns with `Grid.SetColumn` and inserted into `Children` |
| `CS0104` | 15 | MAUI/WinUI conflicts involving `Image`, `Stretch`, `KeyboardAccelerator`, `VerticalAlignment`, and `HorizontalAlignment` | Used explicit WinUI aliases |
| `CS1591` | 69 | Missing documentation for public methods, properties, and enum values | Added XML summaries and retained the warnings |

### Additional fixes

- Removed empty space for `Ui.Number(..., showSlider: false)`.
- Fixed custom palette retention when switching presets and resynchronization of the color editor.
- `UiAdaptiveGrid` preserves existing height constraints and validates duplicate instances and invalid heights.
- `UiPaletteCatalog.Get(Custom)` requires custom values from `UiThemeSettings`.
- Windows chrome detaches keyboard and content-size handlers.
- `Directory.Build.props` enables `TreatWarningsAsErrors`.
- Tests cover boundary behavior in normalization, palettes, contrast, and virtualization.
- Quick and release checks verify that the TRX contains passing tests.
- CI builds a Windows smoke consumer that uses both assemblies.

### Static checks recorded at the time

- Valid XML for `csproj`, `Directory.Build.props`, and `slnx`.
- Valid YAML structure for the three workflows.
- XML summaries on explicitly public declarations and source review of the ambiguous calls in the report.
- A synthetic check of TRX parsing.
- Consistent package versions and the Windows package's dependency on the core package.

The SDK and download access were unavailable in that environment. Restore, build, test, pack, and Windows/Android/iOS smoke were still outstanding. The release needed .NET 10 compilation and a successful GitHub Actions run.

### Windows verification commands

```powershell
dotnet --info
dotnet workload install maui-windows
dotnet restore tests/Laveyana.Maui.UI.Tests/Laveyana.Maui.UI.Tests.csproj
dotnet test tests/Laveyana.Maui.UI.Tests/Laveyana.Maui.UI.Tests.csproj -c Release --logger "trx;LogFileName=local.trx" --results-directory artifacts/trx
python tools/check_trx.py artifacts/trx/local.trx
dotnet restore src/Laveyana.Maui.UI.Windows/Laveyana.Maui.UI.Windows.csproj
dotnet build src/Laveyana.Maui.UI.Windows/Laveyana.Maui.UI.Windows.csproj -c Release
dotnet restore tests/Laveyana.Maui.UI.Smoke/Laveyana.Maui.UI.Smoke.csproj -p:SmokeTargetFramework=net10.0-windows10.0.19041.0
dotnet build tests/Laveyana.Maui.UI.Smoke/Laveyana.Maui.UI.Smoke.csproj -c Release -p:SmokeTargetFramework=net10.0-windows10.0.19041.0
dotnet pack src/Laveyana.Maui.UI/Laveyana.Maui.UI.csproj -c Release -o artifacts/nuget
dotnet pack src/Laveyana.Maui.UI.Windows/Laveyana.Maui.UI.Windows.csproj -c Release -o artifacts/nuget
```

### Manual UI checks identified at the time

1. Standard and unusual DPI settings, transparent Windows title bar, and interactive drag regions.
2. F11, Escape, maximize, minimize, and restoration of the window rectangle.
3. `GraphicsView` HSV picker interaction and slider double-tap on Android and iOS.
4. Animation cancellation, hidden screens, and frame rates on low-powered devices.
5. Virtualized row reuse during fast scrolling and model replacement.
6. Migration of consumer preferences and views while preserving application behavior.

### Release gate at the time

The first public NuGet release required successful GitHub Verify, extended regression including Android and Apple builds, and manual Windows and Android smoke tests. Both packages were treated as prerelease source until then.
