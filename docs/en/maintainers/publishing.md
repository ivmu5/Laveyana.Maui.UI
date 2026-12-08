# GitHub and NuGet publishing

English | [Русский](../../ru/maintainers/publishing.md) · [Documentation](../README.md)

## GitHub

1. Allow workflows in **Settings → Actions → General**. If `master` uses required checks, select the exact job names from a recent Verify run, including NUnit and Windows WinUI + NuGet smoke.
2. Create the `nuget-release` environment. It can require manual review.
3. Set the Actions variable `NUGET_USERNAME` to the exact NuGet.org username.

## NuGet Trusted Publishing

The publisher uses a short-lived OIDC exchange. Configure a Trusted Publishers policy on NuGet.org for the owner `ivmu5`, GitHub repository `Laveyana.Maui.UI`, workflow `publish-nuget.yml`, and environment `nuget-release`. Check all three IDs, `Laveyana.Maui.UI`, `Laveyana.Maui.UI.Windows`, and `Laveyana.Maui.UI.Android`. If NuGet requires a separate registration or reservation for a new ID, complete it before release. [NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)

## Automatic releases

1. Set a new `LaveyanaVersion` in `Directory.Build.props` using [version rules](versioning.md).
2. Merge into `master`. A successful push-triggered Verify for the latest master commit starts Publish NuGet. PR checks, failed runs, and superseded commits cannot publish.
3. If the version has no tag, the publisher creates its GitHub Release at the verified SHA, marks major zero as prerelease, and continues directly to packaging and publishing. All three packages are inspected before OIDC login; core is pushed first.
4. An existing published release is skipped on subsequent Verify runs. A tag without a published release requires review. For a retry, run Publish NuGet on master with the existing release tag. The workflow accepts manual publication and retry only if a successful push-triggered Verify on master exists for the exact tagged commit.

Enabling automatic publishing with an already assigned but unreleased version publishes that version after successful Verify. Use the same version for all packages. Never reuse an already published version for different code.

Extended Regression, device verification and consumer compatibility remain release-readiness checks to complete before merging a version change; they are not automatic publication gates. The `nuget-release` environment can require human approval. Check all three IDs on NuGet.org after release. [V1 readiness](v1-release-readiness.md) · [Device verification](v1-stress-device-verification.md)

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
- Run Extended Regression manually before merging a release version.
- Verify may package candidates for inspection. Publish NuGet starts after successful master Verify for an unreleased version, a published GitHub Release, or an explicit retry. The `v<version>` tag must match the exact source version. Use two digits for the month and omit leading zeros from the monthly sequence.

Only the NuGet publishing job in `nuget-release` has `id-token: write`. The Android package builds on a separate Linux job. Include its package ID in the Trusted Publishing policy.
