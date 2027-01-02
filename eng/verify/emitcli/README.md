# Emit CLI verification

`EmitCliVerifier` is the independent process-level acceptance project for
`tscs --emit [--verbatimModuleSyntax] <file.ts|file.mts>`. It references the CLI only as a build dependency
(`ReferenceOutputAssembly="false"`) and starts the real CLI process for every
check.

Source basis: microsoft/TypeScript v7.1.2, commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`.reference/TypeScript/tsc/cmd/tsc/main.go`,
`.reference/TypeScript/tsc/internal/execute/tsc.go`,
`.reference/TypeScript/tsc/internal/execute/tsc/emit.go`, and
`.reference/TypeScript/tsc/internal/compiler/emitter.go`.
Apache-2.0 modifications: original CLI verifier and read-only Go comparison.

The verifier builds the read-only upstream `cmd/tsc` executable with Go 1.27.4
and runs it with `--ignoreConfig --noCheck --target esnext --module esnext
--noEmitOnError`, adding `--verbatimModuleSyntax` for option-mapped cases. It
compares the emitted `.js`/`.mjs` bytes from that real Go ESNext run with the
UTF-8 bytes written to standard output by `tscs --emit`. The
fixtures cover type erasure, Unicode identifiers and supplementary-plane text,
modern ESNext runtime syntax, retained comments, a semantic type error that
must not block emit, type-only and empty sources, a UTF-8 BOM input, CRLF input,
simple export syntax, `import.meta`, side-effect and type-only imports/exports,
`export *`, `export * as`, dynamic `import()`, forced-module `.mts` output to
`.mjs` bytes, export-order preservation, runtime enum and const-enum lowering,
namespace lowering, parameter-property rewriting, verbatim value-import
preservation, and `.mts` runtime enum output. Each local case also contains a
deliberately invalid `tsconfig.json` to prove that neither path loads project
configuration, and the verifier snapshots the fixture directory to prove that
`--emit` writes no files.

Additional checks cover:

- exact `--version` output, the existing `--scan`, `--parse`, and
  `--listFilesOnly` commands, and the updated `--help` scope and exit codes;
- malformed `--emit` invocations, unsupported extensions and declaration files,
  including `.d.mts` and uppercase `.MTS`, missing files, directories named
  `.ts`, and invalid UTF-8 bytes, all with empty standard output and no
  filesystem writes;
- parse diagnostics with no JavaScript output, exit code 3, and half-open UTF-8
  byte ranges after multibyte text;
- explicit exit code 6 refusals for enum, namespace, parameter-property,
  decorator, value-import, `using`, and auto-accessor inputs outside the
  default guarded `SourceEmitter` slice, with no fallback and no JavaScript
  output;
- `--emit --verbatimModuleSyntax` mapping to
  `SourceEmitOptions.VerbatimModuleSyntax`, including all order interchanges of
  `--emit`, `--verbatimModuleSyntax`, and the input path, duplicate/unknown flag
  rejection, and identical Go-matched bytes across order variants;
- updated `--help` coverage for the `.mts`/module boundary and the separate
  `--check <file.ts>` preview, `--verbatimModuleSyntax` mapping, and exit codes
  7/8.

Run from the repository root:

```powershell
dotnet build eng/verify/emitcli/EmitCliVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/emitcli/bin/Release/net11.0/EmitCliVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Run through the shared offline verifier harness:

```powershell
pwsh eng/verify/run.ps1 -Name emitcli
pwsh eng/verify/run.ps1 -Name emitcli -Aot
```

Pass `--cli <path>` to test a NativeAOT `tscs` executable. The verifier is
NativeAOT-compatible and honors `TSCS_GO1274` when the harness provides an
explicit Go 1.27.4 executable. Both paths are read-only with respect to the
upstream tree; the Go binary is built into a temporary directory.
