# Project file listing verification

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(715a8bf8d11b6ffac48be74167ea8caefa09e7a7).

`ListFilesVerifier` is the independent acceptance project for the source-loading
`tscs --listFilesOnly` command and the public
`TypeScriptCS.Public.Projects` facade. Its unique assembly name is declared in
both the project and `verify.json`; the facade's assembly-info file grants Core
internals only to this verifier.

The verifier builds the read-only upstream `cmd/tsc` binary with Go 1.27.4 and
compares it item by item with the real `tscs` process. It checks exit codes,
stdout, and stderr without tolerance fields. Differential fixtures cover:

- default ES2022 libraries and dependency/importer ordering;
- an explicit bundled library, a config-directory argument, `--project`, short
  and single-dash aliases, case-insensitive option names, and empty/`null`
  project fallback to current-directory search;
- bare `--listFilesOnly` selecting the nearest `tsconfig.json` from the current
  directory through its ancestors, plus the version/help fallback when search
  fails;
- case-sensitive and case-insensitive host path behavior without assuming one
  platform's result;
- malformed tsconfig JSON, invalid option diagnostics, and source syntax errors;
- UTF-16 columns after non-ASCII and supplementary-plane characters;
- missing root files with their explanation chain, no-input projects, missing
  config files/directories, and missing tsconfig.json files in project directories;
- unresolved imports remaining non-semantic for `--listFilesOnly`.

Fail-closed checks cover malformed CLI invocations, project-reference configs,
and `libReplacement`. Direct checks compare the public facade with the internal
ProgramGraph file order, verify ancestor search and search-failure status,
verify detached diagnostic snapshots, and retain exact UTF-8 offsets alongside
displayed UTF-16 columns. The verifier itself is
NativeAOT-compatible; pass `--cli <path>` to exercise a NativeAOT `tscs` build.

Run through the offline verification harness:

```powershell
pwsh eng/verify/run.ps1 -Name listfiles
pwsh eng/verify/run.ps1 -Name listfiles -Aot
```

Or against a manually published NativeAOT CLI:

```powershell
dotnet publish src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj -c Release -r win-x64 -p:PublishAot=true --self-contained true -o .scratch/tscs-aot -m:1 -nr:false
dotnet eng/verify/listfiles/bin/Release/net11.0/ListFilesVerifier.dll --cli .scratch/tscs-aot/tscs.exe
```
