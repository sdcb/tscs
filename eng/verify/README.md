# Verification runner

Apache-2.0 modifications: the unified offline entry point for the repository's
real verification programs. It does not modify verifier sources, tests, CI, or
the read-only upstream tree.

Run every discovered framework-dependent check from the repository root with
PowerShell 7 and the .NET 11 SDK:

```powershell
pwsh eng/verify/run.ps1
```

The script discovers every `*.csproj` under `eng/verify`, builds each project in
Release mode by default with `-m:1` and `-nr:false`, runs its framework-dependent
assembly, and prints one compact line per check. Build output is captured and
printed in full when a build, publish, or verification command fails. Nonzero
exit codes and .NET warnings fail the affected check. `-Configuration Debug` is
available for local diagnosis.

## Discovered programs

| Name | Also requires | NativeAOT |
| --- | --- | --- |
| `accessors` | none | yes |
| `assignment` | upstream internal, Go | no |
| `astdiagnostics` | upstream internal, Go | no |
| `astkinds` | upstream AST, Go | yes |
| `astnodes` | upstream AST | yes |
| `binary` | upstream internal, Go | no |
| `binder` | upstream binder, Go | no |
| `bindings` | upstream internal, Go | no |
| `bundled` | upstream bundled files | yes |
| `checkerflags` | upstream internal, Go | yes |
| `checkerlinks` | upstream internal, Go | no |
| `checkertypes` | upstream internal, Go | yes |
| `clioptions` | none | yes |
| `collections` | none | yes |
| `comments` | upstream internal, Go | no |
| `core` | none | no |
| `declutils` | upstream internal, Go | no |
| `diagnostics` | none | yes |
| `exprast` | upstream internal, Go | yes |
| `filediscovery` | upstream internal, Go | no |
| `flow` | upstream AST, Go | yes |
| `imports` | upstream internal, Go | no |
| `jsdocparser` | upstream internal, Go | no |
| `jsnum` | Go, Node | no |
| `jsonparser` | upstream internal, Go | no |
| `jssyntax` | upstream internal, Go | no |
| `loops` | upstream internal, Go | no |
| `members` | upstream internal, Go | no |
| `modifiers` | upstream internal, Go | yes |
| `module` | upstream tsc root, Go | yes |
| `moduledecl` | upstream internal, Go | no |
| `objects` | upstream internal, Go | no |
| `options` | upstream internal | yes |
| `osvfs` | none | yes |
| `packagejson` | upstream tsc root, Go | yes |
| `parseclasses` | upstream internal, Go | no |
| `parsediag` | upstream internal, Go | no |
| `parsefunctions` | upstream internal, Go | no |
| `parsejsx` | upstream internal, Go | no |
| `parser` | upstream internal, Go | yes |
| `parserlists` | upstream internal, Go | yes |
| `parsesource` | upstream internal, Go | no |
| `parsetypes` | upstream internal, Go | no |
| `paths` | upstream tsc root, Go | no |
| `positionmap` | upstream internal, Go | yes |
| `precedence` | upstream AST, Go | yes |
| `publicparse` | upstream internal | yes |
| `publicscan` | upstream scanner | yes |
| `regexp` | upstream scanner, Go | yes |
| `rescan` | upstream internal, Go | no |
| `scancli` | none | yes |
| `scanner` | none | yes |
| `semver` | upstream tsc root, Go | yes |
| `sourcefile` | upstream internal, Go | yes |
| `sourcemap` | none | yes |
| `spanmap` | none | yes |
| `statements` | upstream internal, Go | no |
| `stringutil` | upstream tsc root, Go | yes |
| `symbol` | none | yes |
| `templates` | upstream internal, Go | no |
| `textwriter` | upstream internal, Go | no |
| `tokenutils` | upstream AST, Go | yes |
| `tsconfig` | upstream internal, Go | no |
| `typedecls` | upstream internal, Go | no |
| `variables` | upstream internal, Go | no |
| `vfs` | none | yes |

Every project needs `dotnet`. The Go group is `assignment`, `astdiagnostics`,
`astkinds`, `binary`, `binder`, `bindings`, `checkerflags`, `checkerlinks`,
`checkertypes`, `comments`, `declutils`, `exprast`, `filediscovery`, `flow`,
`imports`, `jsdocparser`, `jsnum`, `jsonparser`, `jssyntax`, `loops`, `members`,
`modifiers`, `module`, `moduledecl`, `objects`, `packagejson`, `parseclasses`,
`parsediag`, `parsefunctions`, `parsejsx`, `parser`, `parserlists`, `parsesource`,
`parsetypes`, `paths`, `positionmap`, `precedence`, `regexp`, `rescan`, `semver`,
`sourcefile`, `statements`, `stringutil`, `templates`, `textwriter`, `tokenutils`,
`tsconfig`, `typedecls`, and `variables`. `jsnum` additionally requires `node`.
The upstream group is `assignment`, `astdiagnostics`, `astkinds`, `astnodes`,
`binary`, `binder`, `bindings`, `bundled`, `checkerflags`, `checkerlinks`,
`checkertypes`, `comments`, `declutils`, `exprast`, `filediscovery`, `flow`,
`imports`, `jsdocparser`, `jsonparser`, `jssyntax`, `loops`, `members`,
`modifiers`, `module`, `moduledecl`, `objects`, `options`, `packagejson`,
`parseclasses`, `parsediag`, `parsefunctions`, `parsejsx`, `parser`,
`parserlists`, `parsesource`, `parsetypes`, `paths`, `positionmap`, `precedence`,
`publicparse`, `publicscan`, `regexp`, `rescan`, `semver`, `sourcefile`,
`statements`, `stringutil`, `templates`, `textwriter`, `tokenutils`, `tsconfig`,
`typedecls`, and `variables`.

Use `-List` to print the live discovery result, including requirements, AOT
capability, metadata source, and project path. Pass comma-separated names with
`-Name` to run a subset:

```powershell
pwsh eng/verify/run.ps1 -List
pwsh eng/verify/run.ps1 -Name collections,flow,jsnum
pwsh eng/verify/run.ps1 -Name rescan,stringutil
```

With no `-Name`, or with `all`, every discovered project is selected.

## Convention-based auto-discovery

Discovery scans `eng/verify` recursively for `*.csproj`, excluding `bin`, `obj`,
and `.scratch`. The explicit project table in `run.ps1` plus per-directory
`verify.json` manifests are authoritative for the 66 current verifier
directories and record their exact upstream mode, required files, Go/Node use,
custom arguments, and AOT capability. New validators use a small manifest for
their declarations instead of expanding generic heuristics. A newly added
directory is never rejected merely because it has no profile or manifest;
auto-discovery uses the following conventions only as a fallback and attempts
the project by default:

- the output assembly name comes from `<AssemblyName>` or the project file name;
- `--upstream` or `UPSTREAM_TSC_ROOT` marks an upstream requirement. Usage text
  for `scanner`, `ast`, or `bundled` wins first; an explicit `tsc-root` or
  `UPSTREAM_TSC_ROOT` selects `tsc`; otherwise the fallback is `internal`;
- `--repo` adds the repository root argument;
- process calls using `go` or `node` mark those commands as required;
- `<IsAotCompatible>true</IsAotCompatible>` or `<PublishAot>true</PublishAot>`
  marks an inferred project as AOT-capable; otherwise its AOT state is `auto`,
  which is attempted when `-Aot` is supplied rather than silently skipped.

Discovery also rejects duplicate effective `AssemblyName` values across
projects. Every verifier must use a unique, directory-specific assembly name
from its project file or manifest rather than borrowing another verifier's
identity.

An inferred project may not match non-standard arguments. The failed build or
run is reported with its captured output, and the directory can add a manifest
to override any inferred field without editing `run.ps1`.

## Per-directory manifest

A verifier directory may provide `verify.json` (or `.verify.json`, but not both)
to override convention inference. All fields are optional:

```json
{
  "assemblyName": "CustomVerifier",
  "needsUpstream": true,
  "upstreamMode": "internal",
  "upstreamFiles": ["ast/kind_generated.go"],
  "upstreamDirectories": ["bundled/libs"],
  "needsRepo": false,
  "needsGo": true,
  "needsNode": false,
  "commands": ["jq"],
  "arguments": ["--value", "{upstream}", "{repo}"],
  "addUpstreamArgument": true,
  "addRepoArgument": true,
  "supportsAot": false
}
```

`upstreamMode` accepts `internal`, `ast`, `scanner`, `bundled`, `tsc`, or
`none`. Standard `--upstream <mode-path>` and `--repo <repository>` arguments are
added when their flags are enabled. Extra `arguments` expand `{repo}`,
`{project}`, `{projectFile}`, `{internal}`, `{upstream}`, and `{tsc}`. `commands`
lists additional executables that must be available on `PATH`. Unknown fields,
wrong JSON types, and conflicting `needsUpstream`/`upstreamMode` values fail with
the manifest path.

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
directory containing `internal`, an `internal` directory, or a direct internal
subdirectory such as `ast`, `scanner`, or `bundled`. `internal`, `ast`,
`scanner`, and `bundled` are passed directly; `tsc` mode passes the parent `tsc`
root needed by `module`, `packagejson`, `paths`, `semver`, and `stringutil`. The `binder`
manifest disables the default internal argument and passes `{internal}/binder`
through its custom `arguments`. Each selected project
validates its own required files before building. Validation is per project: a
missing upstream input fails the affected checks with the specific missing paths
while unrelated checks continue.

## Go and Node

Go-backed verifiers use the cached Go 1.27.4 toolchain. The runner sets
`GOPROXY=off`, `GOSUMDB=off`, `GOWORK=off`, and `GOTOOLCHAIN=go1.27.4`, locates
`golang.org/toolchain@v0.0.1-go1.27.4.<platform>` under `GOMODCACHE`, and puts
its `bin` directory first on `PATH`. It also sets `TSCS_GO1274` to that resolved
executable so verifiers with their own tool-path lookup use the exact same
offline toolchain. No toolchain or module is downloaded. If the cached toolchain
is unavailable, only Go-backed checks fail with that reason.

`jsnum` invokes a local `node` executable for its binary64 and BigInt
differentials. Missing `node` fails `jsnum` while other selected checks continue.
Additional executable requirements are declared with manifest `commands`.

## Optional NativeAOT

`-Aot` first runs every selected program normally, then publishes each selected
AOT-capable or `auto` project for the current runtime identifier with
`PublishAot=true` and executes the native image. Publish outputs stay under the
ignored `artifacts/verify/aot/<name>` directory.

```powershell
pwsh eng/verify/run.ps1 -Aot
pwsh eng/verify/run.ps1 -Name flow,jsnum,stringutil -Aot
```

The current framework-only group is `assignment`, `astdiagnostics`, `binary`,
`binder`, `bindings`, `checkerlinks`, `comments`, `core`, `declutils`,
`filediscovery`, `imports`, `jsdocparser`, `jsnum`, `jsonparser`, `jssyntax`,
`loops`, `members`, `moduledecl`, `objects`, `parseclasses`, `parsediag`,
`parsefunctions`, `parsejsx`, `parsesource`, `parsetypes`, `paths`, `rescan`,
`statements`, `templates`, `textwriter`, `tsconfig`, `typedecls`, and `variables`;
the other 33 registered programs are marked AOT-capable. `jsnum` currently
differs by one ULP in a native JsNum exponentiation check, so its AOT phase is
reported as skipped while its framework verification still runs. Inferred future
projects default to `auto`, and are attempted under `-Aot` unless a manifest
sets `"supportsAot": false`. NativeAOT publishing uses only the locally
installed SDK, cached packs, and native C/C++ toolchain; the script does not
install anything and reports captured compiler output when a prerequisite is
missing.

## Offline behavior and exit status

The runner disables telemetry and NuGet audit, uses
`NUGET_CERT_REVOCATION_MODE=offline`, and never fetches upstream sources,
dependencies, or tools at runtime. It also passes `--disable-build-servers` to
prevent compiler or MSBuild servers from lingering after the command.

A run succeeds only when every selected build, publish, and verification process
exits with code zero without .NET warnings. Project preflight failures,
including missing upstream files, the offline Go 1.27.4 toolchain, or Node, are
reported per project. If one selected project fails, the script prints its
captured stdout and stderr, continues running the remaining selected projects,
prints a compact summary, and exits with code one. Generated binaries, caches,
and test scratch files remain ignored.
