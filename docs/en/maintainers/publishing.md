# GitHub and NuGet publishing

English | [Русский](../../ru/maintainers/publishing.md) · [Documentation](../README.md)

## GitHub

1. Allow workflows in **Settings → Actions → General**. If `master` uses required checks, select the exact job names from a recent Verify run, including NUnit and Windows WinUI + NuGet smoke.
2. Create the `nuget-release` environment. It can require manual review.
3. Set the Actions variable `NUGET_USERNAME` to the exact NuGet.org username.

## NuGet Trusted Publishing

The publisher uses a short-lived OIDC exchange. Configure a Trusted Publishers policy on NuGet.org for the owner `ivmu5`, GitHub repository `Laveyana.Maui.UI`, workflow `publish-nuget.yml`, and environment `nuget-release`. Check all three IDs, `Laveyana.Maui.UI`, `Laveyana.Maui.UI.Windows`, and `Laveyana.Maui.UI.Android`. If NuGet requires a separate registration or reservation for a new ID, complete it before release. [NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)

## Preparing a candidate

Pull requests, Verify, Extended Regression, and merging into `master` validate source and candidates. Publishing is triggered by an explicitly published GitHub Release. S09 removed automatic releases after Verify.

CI builds the three candidates and checks archive structure, metadata, aligned versions, platform dependencies, and analyzer placement. Before publication, candidates must not be distributed as released packages. The first V1 source version is `1.26.12.1`. Assign each new public version in a separate PR.

Before V1, complete the readiness and device checks and check the NuGet policy, environment, and `NUGET_USERNAME`. Use Verify for candidate inspection. The publish workflow is for an approved release. [V1 readiness](v1-release-readiness.md) · [Device verification](v1-stress-device-verification.md)

## Publishing an approved release

1. Update `LaveyanaVersion` in `Directory.Build.props` using `v.YY.MM.vv`, for example `0.26.11.1`. Assign the monthly sequence for a publication and restart it at `1` in a new month or on a global version change. [Version rules](versioning.md)
2. Wait for successful Verify on `master` and run Extended Regression manually before the first public release. Both must pass, including the platform builds.
3. Create an annotated tag `v<version>`, for example `v0.26.11.1`, on the approved `master` commit.
4. Publish a GitHub Release for that tag. Mark global version `0` as **Pre-release** on GitHub. NuGet considers the numeric version and its suffix separately from the GitHub label.
5. GitHub Actions validates the tag, version, commit ancestry, and tests. It compiles the platform consumers, packs all three candidates, and publishes the core package before Windows and Android. The workflow accounts for NuGet's normalization of months `01` through `09`.
6. Check that all three packages appear on NuGet.org and complete validation.

## Local verification commands

```powershell
dotnet --info
dotnet workload install maui-windows
dotnet restore tests/Laveyana.Maui.UI.Tests/Laveyana.Maui.UI.Tests.csproj
dotnet test tests/Laveyana.Maui.UI.Tests/Laveyana.Maui.UI.Tests.csproj -c Release
dotnet build src/Laveyana.Maui.UI.Windows/Laveyana.Maui.UI.Windows.csproj -c Release
dotnet pack src/Laveyana.Maui.UI/Laveyana.Maui.UI.csproj -c Release -o artifacts/nuget
dotnet pack src/Laveyana.Maui.UI.Windows/Laveyana.Maui.UI.Windows.csproj -c Release -o artifacts/nuget
```

Linux can run portable tests without the Windows workload. iOS and Mac Catalyst require macOS and Xcode. Extended Regression builds the Apple consumer monthly and on demand.

## CI policy

- Pull requests and `master` run quick verification.
- On the first day of each month, Extended Regression repeats UI and Core tests five times and builds Android and Apple smoke consumers.
- Run Extended Regression manually before release.
- Verify may package candidates for inspection. Publishing starts only from a published GitHub Release with a `v<version>` tag that matches the exact source version. Use two digits for the month and omit leading zeros from the monthly sequence.

Only the NuGet publishing job in `nuget-release` has `id-token: write`. The Android package builds on a separate Linux job. Include its package ID in the Trusted Publishing policy.
