# AST diagnostics verification

Apache-2.0 modifications. Ported from microsoft/TypeScript v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), `internal/ast/diagnostic.go`
and `internal/ast/diagnostic_test.go`.

This verifier references the real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`
assembly and builds a temporary Go module that imports the pinned upstream
`internal/ast` package. It compares diagnostic construction, nil/empty slices,
message chains, related information, cloning, localization, equality/order
matrices, real `SourceFile` association, `FileName` path ordering, `PathKey`
grouping and lookup, per-file sorted snapshots, sorted-cache invalidation, and
global/file combined ordering.

The current `SourceFile` contract exposes `FileName`, `PathKey`, and `Text` but
does not yet expose content-mapper `SpanMap()` or `OriginalText()`. Alias-span
argument substitution therefore remains outside this verifier until those real
members land; stored message arguments remain unchanged.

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
