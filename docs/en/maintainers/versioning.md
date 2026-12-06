# Laveyana versioning with v.YY.MM.vv

English | [Русский](../../ru/maintainers/versioning.md) · [Documentation](../README.md)

Laveyana.Maui.UI builds use the four-component format `v.YY.MM.vv`.

| Component | Meaning |
| --- | --- |
| `v` | Global library version. Version 0 indicates early development and version 1 starts the first stable series. Later changes are assigned deliberately. |
| `YY` | Last two digits of the release year, such as `26`. |
| `MM` | Two-digit release month from `01` through `12`. |
| `vv` | Publication number for that month, starting at `1` without leading zeros. |

Examples include `0.26.11.1` for the first early release in November 2026, `0.26.11.2` for the next November release, `0.26.12.1` for the first December release, and `1.27.01.1` for a January 2027 stable-series release.

Assign a new monthly sequence when preparing a release. Commits and CI runs use the current source version. Start `vv` again at `1` when the month or global version changes. Change `v` as a separate library lifecycle decision. For example, `1.26.12.1` is the first V1 release in December 2026. `Laveyana.Maui.UI`, `Laveyana.Maui.UI.Windows`, and `Laveyana.Maui.UI.Android` all use the same value from the root `Directory.Build.props`.

## GitHub and NuGet

- Source value: `<LaveyanaVersion>0.26.11.1</LaveyanaVersion>`.
- Git tag and GitHub Release: `v0.26.11.1`. The leading letter `v` belongs to the tag.
- Normalized NuGet version: `0.26.11.1`.
- NuGet normalizes leading zeros in numeric components. For example, the Git tag `v1.27.01.1` maps to the package version `1.27.1.1`. The version check and publish workflow account for normalization.
- API compatibility follows the library's release decisions. NuGet cannot infer SemVer-style compatibility from the calendar components. The project does not guarantee compatibility before global version 1.
- Major-zero releases are marked **Pre-release** in GitHub. A numeric NuGet version such as `0.26.11.1` has no prerelease suffix. The current version validator accepts the four numeric components.

Run `python tools/check_version.py` to validate the source version without the SDK, `python tools/check_version.py --tag v0.26.11.1` to check a tag, and `python -m unittest discover -s tools -p test_versioning.py` to test the rules.

[NuGet version conventions](https://learn.microsoft.com/en-us/nuget/concepts/package-versioning)
