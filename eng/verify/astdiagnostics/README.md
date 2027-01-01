# AST diagnostics verification

Apache-2.0 modifications. Ported from microsoft/TypeScript v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), `internal/ast/diagnostic.go`
and `internal/ast/diagnostic_test.go`.

This verifier compiles only the diagnostic slice and its real dependencies from
`src/TypeScriptCS.Core`: `Ast/Diagnostic*.cs`, `Text.cs`, `Diagnostics/*.cs`,
`ModuleKind.cs`, and `TsPath/PathText.cs`. It builds a temporary Go module that
imports the pinned upstream `internal/ast` package and compares diagnostic
construction, nil/empty slices, message chains, related information, cloning,
localization, equality/order matrices, and fileless collection deduplication and
stable sorting.

Build and run from the repository root:

```powershell
dotnet build eng/verify/astdiagnostics/AstDiagnosticsVerifier.csproj -m:1 -nr:false
dotnet eng/verify/astdiagnostics/bin/Debug/net11.0/AstDiagnosticsVerifier.dll --upstream ../upstream/tsc/internal
```

With the reference checkout, use `--upstream .reference/TypeScript/tsc/internal`.
The Go oracle runs offline with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and
`GOPROXY=off`. Temporary Go files are created under the system temp directory
and removed after the comparison. The verifier does not write to the upstream
tree or to any other worktree.
