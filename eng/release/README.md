# Release engineering

This directory contains the validation helpers used by the M0 CI and release
workflows. The scripts target PowerShell 7 and have no external module dependencies.

## Workflow behavior

- `.github/workflows/ci.yml` runs on pushes to `main`, pull requests, and manual
  dispatches. On Windows and Linux it resolves the project version, builds the
  solution, packs the Core and CLI NuGet/symbol packages, validates their payloads,
  installs the CLI from a local-only feed, and verifies the CLI version and error codes.
- `.github/workflows/release.yml` runs on pushed `v*` tags and manual dispatches.
  A tag is publishable only when it equals `v<Version>` from `Directory.Build.props`
  and points to a commit that is an ancestor of `main`. Manual dispatches perform the
  complete build, packaging, Native AOT, archive, and checksum rehearsal, but never
  enter the publish job.
- Native AOT archives are produced for `win-x64`, `win-x86`, `win-arm64`,
  `linux-x64`, `linux-arm64`, `osx-x64`, and `osx-arm64`. Every archive contains the
  executable, `LICENSE`, `NOTICE.txt`, `THIRD_PARTY_NOTICES.md`, and a short `README.txt`.
- The assembled release bundle contains the seven platform archives, both `.nupkg`
  packages, both `.snupkg` symbol packages, the three compliance files at the top
  level, and a verified `SHA256SUMS.txt`.
- GitHub Releases created from a valid tag are always marked preview
  (`--prerelease`, with `Preview` in the title). NuGet packages are attached as release
  assets only; this workflow does not publish to NuGet.org or configure registry secrets.

## Future NuGet publication

The `packages` artifact is deliberately separated from the release bundle so a future
opt-in NuGet.org publisher job can consume the exact validated packages. Such a job
should use a protected GitHub environment and explicit secret, and remain disabled in
the M0 workflow. No NuGet publication credentials are present here.

## Local checks

```powershell
pwsh ./eng/release/Get-ProjectVersion.ps1 -PropsPath ./Directory.Build.props
pwsh ./eng/release/Test-Packages.ps1 -PackageDirectory ./artifacts/packages -Version 0.1.0-preview.1 -RepositoryRoot .
pwsh ./eng/release/Test-ToolInstall.ps1 -PackageDirectory ./artifacts/packages -Version 0.1.0-preview.1
pwsh ./eng/release/Test-ReleaseArchives.ps1 -AssetDirectory ./release-assets -Version 0.1.0-preview.1 -RepositoryRoot .
pwsh ./eng/release/New-Checksums.ps1 -Directory ./release-assets
```
