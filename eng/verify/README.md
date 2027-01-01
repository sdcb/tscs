# Verification runner

Apache-2.0 modifications: the unified offline entry point for the repository's
real verification programs. It does not modify verifier sources, tests, CI, or
the read-only upstream tree.

Run every registered framework-dependent check from the repository root with
PowerShell 7 and the .NET 11 SDK:

```powershell
pwsh eng/verify/run.ps1
```

The script builds each real verifier project in Release mode by default with
`-m:1` and `-nr:false`, runs its framework-dependent assembly, and prints one
compact line per check. Build output is captured and printed in full if a build,
publish, or verification command fails. Nonzero exit codes and .NET warnings
fail the affected check. `-Configuration Debug` is available for local
diagnosis.

## Covered programs

| Name | Real project | Also requires | NativeAOT |
| --- | --- | --- | --- |
| `astkinds` | `eng/verify/astkinds/AstKindVerifier.csproj` | upstream AST and Go | yes |
| `bundled` | `eng/verify/bundled/BundledVerifier.csproj` | upstream bundled files | yes |
| `collections` | `eng/verify/collections/CollectionsVerifier.csproj` | none | yes |
| `comments` | `eng/verify/comments/TypeScriptCS.Comments.Verify.csproj` | upstream internal sources and Go | no |
| `core` | `eng/verify/core/Core.Verify.csproj` | none | no |
| `diagnostics` | `eng/verify/diagnostics/TypeScriptCS.Diagnostics.Verify.csproj` | none | yes |
| `options` | `eng/verify/options/OptionsVerifier.csproj` | upstream options and diagnostics | yes |
| `parser` | `eng/verify/parser/ParserVerifier.csproj` | upstream internal sources and Go | yes |
| `positionmap` | `eng/verify/positionmap/PositionMapVerify.csproj` | upstream position-map tests and Go | yes |
| `precedence` | `eng/verify/precedence/PrecedenceVerifier.csproj` | upstream AST/parser and Go | yes |
| `sourcemap` | `eng/verify/sourcemap/SourceMapVerify.csproj` | none | yes |

Every project needs `dotnet`. The Go-required group is `astkinds`, `comments`,
`parser`, `positionmap`, and `precedence`. The upstream-required group is
`astkinds`, `bundled`, `comments`, `options`, `parser`, `positionmap`, and
`precedence`. Selecting projects outside those groups never probes Go or
upstream paths.

Use `-List` to print the inventory, including each program's dependencies and
NativeAOT status. Pass one or more comma-separated names with `-Name` to run a
subset in inventory order:

```powershell
pwsh eng/verify/run.ps1 -List
pwsh eng/verify/run.ps1 -Name core,diagnostics,collections
pwsh eng/verify/run.ps1 -Name parser,positionmap
```

Unknown registered names fail before any build starts. With no `-Name`, or with
`all`, the script runs every covered program.

## Automatic project discovery

On every invocation the runner scans `eng/verify` recursively for `*.csproj`
files, excluding `bin` and `obj`, and compares them with its registered project
table. An unregistered project is never silently omitted:

- `-List` prints each unregistered project path and name with a registration
  reminder.
- A default or `all` run fails before building and tells the maintainer to
  register the discovered project in `eng/verify/run.ps1`.
- An explicit `-Name` run prints a clear warning for unrelated unregistered
  projects, and selecting an unregistered project by name fails with that
  reason.

Registration records a project's assembly name, runtime arguments, upstream
files, Go requirement, and NativeAOT capability. Adding a new verifier therefore
requires one metadata entry in the runner rather than relying on heuristics.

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
`bundled` leaf for a selected single-program run. It checks the exact files and
directories read by every selected verifier, including the extra `--repo` root
passed to `options`, and reports a missing-root or missing-file error before
building. It never writes to the upstream directory.

The `astkinds`, `comments`, `parser`, `positionmap`, and `precedence` verifiers
invoke the Go toolchain to run extracted or upstream tests. For runs that need
Go, the script sets `GOPROXY=off`, `GOSUMDB=off`, `GOWORK=off`, and
`GOTOOLCHAIN=local`, so no toolchain or module is downloaded. The Go executable
must already be installed and available on `PATH`.

## Optional NativeAOT

`-Aot` first runs every selected program normally, then publishes each selected
NativeAOT-capable program for the current runtime identifier with
`PublishAot=true` and executes the native image. Publish outputs stay under the
ignored `artifacts/verify/aot/<name>` directory.

```powershell
pwsh eng/verify/run.ps1 -Aot
pwsh eng/verify/run.ps1 -Name bundled,parser -Aot
```

The NativeAOT-capable group is `astkinds`, `bundled`, `collections`,
`diagnostics`, `options`, `parser`, `positionmap`, `precedence`, and `sourcemap`.
`core` and `comments` remain framework-only because their current verifiers call
reflection-based `System.Text.Json` APIs that trigger NativeAOT diagnostics.
With `-Aot`, both still run normally and their optional AOT phase is reported as
skipped. NativeAOT publishing uses only the locally installed SDK, cached packs,
and native C/C++ toolchain; the script does not install anything and reports
the captured compiler output when a prerequisite is missing.

## Offline behavior and exit status

The runner disables telemetry and NuGet audit, uses
`NUGET_CERT_REVOCATION_MODE=offline`, and never fetches upstream sources,
dependencies, or tools at runtime. It also passes `--disable-build-servers` to
prevent compiler or MSBuild servers from lingering after the command.

A run succeeds only when every selected build, publish, and verification
process exits with code zero without .NET warnings. If one selected project
fails to build or verify, the script prints its captured stdout and stderr,
continues running the remaining selected projects, prints a compact summary,
and exits with code one. Generated binaries, caches, and test scratch files
remain ignored.
