# Syntax-tree CLI verification

`ParseCliVerifier` starts the real `tscs` CLI as child processes and verifies the `--parse <file>` syntax-tree preview. The verifier references the CLI project only as a build dependency (`ReferenceOutputAssembly="false"`) and does not call CLI code in-process.

Source basis: microsoft/TypeScript v7.1.2, commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, `.reference/TypeScript/tsc/internal/core/core.go`, `.reference/TypeScript/tsc/internal/parser/parser.go`, and the public read-only parsing facade. Apache-2.0 modifications: original process-level CLI verifier.

The checks cover:

- Existing `--version`, `--help`, `--scan`, unsupported compilation, and malformed invocation behavior.
- Exact upstream `GetScriptKindFromFileName` extension inference for `.ts`, `.tsx`, `.mts`, `.cts`, `.js`, `.jsx`, `.mjs`, `.cjs`, and `.json`, including extension casing.
- Complete preorder node records for TypeScript, TSX, JavaScript, and JSON source files, including depth, kind, unsigned 32-bit flags, UTF-8 byte `pos`/`end`, and root `scriptKind`.
- Diagnostics emitted after node records in production order, with error diagnostics producing exit code 3 rather than success.
- UTF-8 byte offsets after multi-byte identifiers and supplementary-plane characters, including diagnostic ranges.
- Explicit exit code 2 for unsupported extensions and exit code 1 for I/O and invalid UTF-8 errors; `--help` still documents exit code 4 for parser slices that hit a not-yet-migrated branch.
- Decorated class properties, methods, parameters, and top-level classes parsed through the real CLI, with every preorder node record, depth, kind, unsigned flags, UTF-8 offset, and script kind compared field-for-field against the read-only Go parser.

Run from the repository root:

```powershell
dotnet build eng/verify/parsecli/ParseCliVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/parsecli/bin/Release/net11.0/ParseCliVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Run through the shared offline verifier harness:

```powershell
pwsh eng/verify/run.ps1 -Name parsecli
pwsh eng/verify/run.ps1 -Name parsecli -Aot
```

The verifier defaults to the framework-dependent CLI produced by the project reference. Pass `--cli <path>` to test a NativeAOT `tscs` executable. This validates syntax-tree preview output only; parsing is not claimed to be complete, and type checking, emit, project loading, and compilation remain unavailable.

The Go oracle is an in-package overlay test in `parse_oracle_test.go`. At runtime the verifier creates a temporary overlay that hides the upstream `parser_test.go` and adds the oracle without writing under the upstream tree. Go runs with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, `GOPROXY=off`, `GOSUMDB=off`, and `GOFLAGS=-mod=readonly`. Set `TSCS_GO1274` to an explicit Go 1.27.4 executable if needed. The default upstream internal directory is `.reference/TypeScript/tsc/internal`; pass `--upstream <tsc/internal>` or use the repository verification runner to select another read-only checkout.
