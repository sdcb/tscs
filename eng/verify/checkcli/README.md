# Strict check CLI verification

`CheckCliVerifier` is the independent process-level acceptance project for
`tscs --check <file.ts>`. It references the CLI only as a build dependency
(`ReferenceOutputAssembly="false"`) and starts the real CLI process for every
check.

Source basis: microsoft/TypeScript v7.1.2, commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`.reference/TypeScript/tsc/internal/compiler/program.go`,
`.reference/TypeScript/tsc/internal/checker/checker.go`, and
`.reference/TypeScript/tsc/internal/scanner/scanner.go`.
Apache-2.0 modifications: original CLI verifier and read-only Go oracle.

The verifier builds a small Go oracle in a temporary module against the
read-only upstream `tsc/internal` tree. The oracle constructs a real Go
`Program` with the same fixed `noLib`, `strict`, ES2022, ESNext module, Bundler
resolution, and empty `types` configuration used by `SourceChecker`, then
reports real syntactic and semantic diagnostics with Go line and UTF-16
character positions. The verifier compares those observations with the exact
line-oriented stdout, exit code, ordering, related diagnostics, codes, messages,
and UTF-8/UTF-16 positions produced by `tscs --check`.

Coverage includes:

- clean strict checks, primitive and literal assignability `TS2322`
  diagnostics, supported expressions, binder redeclaration diagnostics,
  related-diagnostic formatting when supplied by the API, strict inferred
  `let`/`const` locals, function declarations, `export`-modified variables,
  semantic diagnostics before function declarations, interface and type-alias
  declarations, object-literal initializers, and ambient-initializer grammar;
- syntax diagnostics with exit code 3, pure semantic diagnostics with exit code
  7, and genuine unsupported checker boundaries with exit code 8, including
  partial semantic diagnostics emitted before an unsupported `noImplicitAny`
  `AutoType` branch;
- UTF-8 BOM input, Unicode identifiers and supplementary-plane characters,
  CRLF line endings, UTF-16 display columns, and LF-terminated stdout;
- mandatory ignore of a conflicting `tsconfig.json`, no disk writes, invalid
  UTF-8, missing files, malformed invocations, rejected extensions and
  declaration files, and preserved scan/parse/emit/listFilesOnly/help behavior;
- exact `--version` output and documented `--help` scope, fixed checker
  options, user-readable diagnostic format, and exit codes 0/1/2/3/7/8.

Run from the repository root:

```powershell
dotnet build eng/verify/checkcli/CheckCliVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/checkcli/bin/Release/net11.0/CheckCliVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Run through the shared offline verifier harness:

```powershell
pwsh eng/verify/run.ps1 -Name checkcli
pwsh eng/verify/run.ps1 -Name checkcli -Aot
```

Pass `--cli <path>` to test a NativeAOT `tscs` executable. The verifier itself
is NativeAOT-compatible, honors `TSCS_GO1274` for an explicit Go 1.27.4
executable, and writes generated Go build inputs only to temporary directories.
