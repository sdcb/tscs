# tsc# (`tscs`)

`tscs` is an independent C#/.NET migration of the Go TypeScript compiler in
Microsoft TypeScript v7.1.2 (`microsoft/TypeScript` commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The read-only Go
`tsc/internal` tree is the sole behavioral source for the migration.

## Status

This repository is at **M0, project skeleton** (`0.1.0-preview.1`). The TypeScript
compiler is **not implemented**: scanning, parsing, binding, type checking, emitting,
project loading, and watch facilities are unavailable in this preview.

The command-line entry point currently supports only:

- `tscs --version` prints `Version 0.1.0-preview.1` and exits with code 0.
- `tscs --help` prints the preview help text and exits with code 0.
- Every other invocation, including no arguments and source-file arguments, fails
  closed with a diagnostic on standard error and exit code 2.

This first slice exists to establish build, packaging, command-line, and provenance
boundaries. It does not claim compiler compatibility.

## Requirements

- .NET SDK `11.0.101` (pinned by `global.json`)

## Build and package

```powershell
dotnet build TypeScriptCS.slnx -c Release -m:1 -nr:false
dotnet pack src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -o artifacts/packages -m:1 -nr:false
dotnet pack src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -o artifacts/packages -m:1 -nr:false
```

The NuGet packages use the names inherited from the tsc# project layout:

- `Sdcb.TypeScriptCS.Core`
- `Sdcb.TypeScriptCS.Cli` (a framework-dependent .NET tool named `tscs`)

Both packages target `net11.0`, include symbol packages (`.snupkg`), and carry the
repository icon, README, and compliance files. Native AOT is enabled as a publish
capability; it is off by default for ordinary builds and tool packing:

```powershell
dotnet publish src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -r win-x64 -p:PublishAot=true --self-contained true -m:1 -nr:false
```

## Layout

- `src/TypeScriptCS.Core/` - compiler core assembly; currently contains only version metadata
- `src/TypeScriptCS.Cli/` - `tscs` executable and .NET tool package
- `assets/icon.png` - 512 x 512 package icon
- `NOTICE.txt` - unmodified upstream notice retained for redistribution compliance
- `THIRD_PARTY_NOTICES.md` - provenance summary and license inventory

## Provenance and license

The project is licensed under Apache-2.0. `LICENSE` reproduces the upstream
`LICENSE.txt` (identical to `tsc/LICENSE`), and `NOTICE.txt` reproduces the upstream
notice without modification. The upstream snapshot is Microsoft TypeScript v7.1.2,
commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`; see `THIRD_PARTY_NOTICES.md` for
the complete inventory.
