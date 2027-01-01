# Release engineering

This directory contains the validation helpers used by the M0 CI and release
workflows. The scripts target PowerShell 7 and have no external module dependencies.

## Workflow behavior

- `.github/workflows/ci.yml` runs on pushes to `main`, pull requests, and manual
  dispatches. On Windows and Linux it resolves the project version, builds the
  solution, packs the Core and CLI NuGet/symbol packages, validates their payloads,
  installs the CLI from a local-only feed, and runs `Test-Cli.ps1` against that
  local .NET tool. The smoke test covers the version/help contract, `--scan`,
  `--parse`, `--listFilesOnly -p`, diagnostic paths, and fail-closed error codes.
- `.github/workflows/release.yml` runs on pushed `v*` tags and manual dispatches.
  A tag is publishable only when it equals `v<Version>` from `Directory.Build.props`
  and points to a commit that is an ancestor of `main`. Manual dispatches perform the
  complete build, packaging, Native AOT, archive, and checksum rehearsal, but never
  enter the publish job.
- Native AOT archives are produced for `win-x64`, `win-x86`, `win-arm64`,
  `linux-x64`, `linux-arm64`, `osx-x64`, and `osx-arm64`. Every archive contains the
  executable, `LICENSE`, `NOTICE.txt`, `THIRD_PARTY_NOTICES.md`, and a short `README.txt`.
  The release matrix runs the same `Test-Cli.ps1` fixture contract against every
  published native executable using PowerShell 7.
- The assembled release bundle contains the seven platform archives, both `.nupkg`
  packages, both `.snupkg` symbol packages, the three compliance files at the top
  level, and a verified `SHA256SUMS.txt`.
- GitHub Releases created from a valid tag are always marked preview
  (`--prerelease`, with `Preview` in the title). NuGet packages are attached as release
  assets only; this workflow does not publish to NuGet.org or configure registry secrets.

The short `README.txt` generated inline by the release workflow is an archive
installation note and is not the authoritative command reference; its inline
boilerplate still uses older M0 wording. Updating that workflow-embedded text
requires a workflow change, which is outside the release-script scope. Supported
preview commands, limitations, and exit codes are documented in the repository
`README.md` and enforced by `Test-Cli.ps1`.

## CLI smoke contract

`Test-Cli.ps1` accepts any directly executable `tscs` target: a locally installed
`.NET` tool apphost (`tscs.exe` on Windows or `tscs` on Unix), a built apphost,
or a self-contained NativeAOT binary. It uses `ProcessStartInfo.ArgumentList`,
so executable paths, fixture directories, config names, and input file names may
contain spaces without shell-specific quoting. It does not invoke a shell,
`bash`, `cmd`, or platform-specific utilities.

Each run creates a unique temporary directory containing a project folder and
files with spaces in their names, then removes it in a `finally` block. The
fixture checks:

- exact `--version` output and exit 0, plus required help sections and exit 0;
- retained fail-closed assertions for missing arguments, a source file passed
  without a command, and mixed `--version --help` arguments (exit 2, empty
  standard output, expected standard-error diagnostic);
- `--scan` token NDJSON, UTF-8 byte ranges, EOF, and missing-input exit 1;
- `--parse` syntax-tree NDJSON, parse-diagnostic exit 3, unsupported-extension
  exit 2, and missing-input exit 1;
- `--listFilesOnly -p` with default bundled libraries, dependency-first source
  order, LF output, reversed option order, diagnostic exit 1 with files still
  listed, TS5058 missing-config exit 1, project-reference fail-closed exit 5
  with empty standard output, and malformed invocation exit 2.

The script relies only on PowerShell 7 and .NET APIs available on Windows,
Linux, and macOS. It uses whatever executable the caller supplies, so the same
checks apply to the local tool installed from a NuGet package and to each
NativeAOT release artifact without allowing either to fall back to `dotnet`.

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
pwsh ./eng/release/Test-Cli.ps1 -Executable <path-to-tscs-or-tscs-aot> -Version 0.1.0-preview.1
pwsh ./eng/release/Test-ReleaseArchives.ps1 -AssetDirectory ./release-assets -Version 0.1.0-preview.1 -RepositoryRoot .
pwsh ./eng/release/New-Checksums.ps1 -Directory ./release-assets
```
