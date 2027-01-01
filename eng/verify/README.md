# Verification runner

Apache-2.0 modifications: the unified offline entry point for the repository's
real verification programs. It does not modify verifier sources, tests, CI, or
the read-only upstream tree.

Run all checks from the repository root with PowerShell 7 and the .NET 11 SDK:

```powershell
pwsh eng/verify/run.ps1
```

The script builds each real verifier project in Release mode by default with
`-m:1` and `-nr:false`, runs its framework-dependent assembly, and prints one
compact line per check. Build output is captured and printed in full if a build,
publish, or verification command fails. Nonzero exit codes and .NET warnings
fail the run. `-Configuration Debug` is available for local diagnosis.

## Covered programs

| Name | Real project | Also requires | NativeAOT |
| --- | --- | --- | --- |
| `core` | `eng/verify/core/Core.Verify.csproj` | none | no |
| `diagnostics` | `eng/verify/diagnostics/TypeScriptCS.Diagnostics.Verify.csproj` | none | yes |
| `sourcemap` | `eng/verify/sourcemap/SourceMapVerify.csproj` | none | yes |
| `astkinds` | `eng/verify/astkinds/AstKindVerifier.csproj` | upstream AST and Go | yes |
| `bundled` | `eng/verify/bundled/BundledVerifier.csproj` | upstream bundled files | yes |

Every project needs `dotnet`. Only `astkinds` checks for `go`, and only
`astkinds` and `bundled` resolve and validate upstream inputs. Selecting projects
that do not need Go or upstream never probes those dependencies.

Use `-List` to print the same inventory. Pass one or more comma-separated names
with `-Name` to run a subset in the inventory order:

```powershell
pwsh eng/verify/run.ps1 -List
pwsh eng/verify/run.ps1 -Name core,diagnostics
pwsh eng/verify/run.ps1 -Name astkinds
```

Unknown names fail before any build starts. With no `-Name`, or with `all`, the
script runs every covered program.

## Upstream inputs

`-UpstreamRoot` accepts an absolute or relative path. Relative paths resolve
from the caller's current directory. When omitted, the default root is
`.reference/TypeScript` inside the repository, resolved as
`.reference/TypeScript/tsc/internal`.

```powershell
pwsh eng/verify/run.ps1
pwsh eng/verify/run.ps1 -UpstreamRoot .reference/TypeScript/tsc/internal
pwsh eng/verify/run.ps1 -Name bundled -UpstreamRoot ../upstream/tsc/internal
```

The resolver accepts a TypeScript root containing `tsc/internal`, a `tsc`
directory containing `internal`, an `internal` directory, or a direct `ast` or
`bundled` leaf for a selected single-program run. It checks the exact files each
selected verifier reads and reports a missing-root or missing-file error before
building. It never writes to the upstream directory.

The `astkinds` verifier invokes the Go toolchain to evaluate the extracted
oracle. For runs that need Go, the script sets `GOPROXY=off`, `GOSUMDB=off`,
`GOWORK=off`, and `GOTOOLCHAIN=local`, so no toolchain or module is downloaded.
The Go executable must already be installed and available on `PATH`.

## Optional NativeAOT

`-Aot` first runs every selected program normally, then publishes each selected
AOT-capable program for the current runtime identifier with
`PublishAot=true` and executes the native image. Publish outputs stay under the
ignored `artifacts/verify/aot/<name>` directory.

```powershell
pwsh eng/verify/run.ps1 -Aot
pwsh eng/verify/run.ps1 -Name bundled,astkinds -Aot
```

`core` remains framework-only because its current verifier calls
reflection-based `System.Text.Json` APIs that trigger NativeAOT diagnostics.
With `-Aot`, `core` still runs normally and its optional AOT phase is reported as
skipped. The other four programs are published and executed as native images,
including the Go-backed `astkinds` oracle. NativeAOT publishing uses only the
locally installed SDK, cached packs, and native C/C++ toolchain; the script does
not install anything and fails with the captured compiler output when a
prerequisite is missing.

## Offline behavior and exit status

The runner disables telemetry and NuGet audit, uses
`NUGET_CERT_REVOCATION_MODE=offline`, and never fetches upstream sources,
dependencies, or tools at runtime. It also passes `--disable-build-servers` to
prevent compiler or MSBuild servers from lingering after the command. A run
succeeds only when every selected build, publish, and verification process
exits with code zero without .NET warnings. On failure the script prints the
captured stdout and stderr and exits with code one; generated binaries, caches,
and test scratch files remain ignored.
