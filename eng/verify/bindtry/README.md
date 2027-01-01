# BindTry slice verification

This verifier references the real `TypeScriptCS.Core` project. The narrow
`InternalsVisibleTo("BindTryVerifier")` declaration in
`src/TypeScriptCS.Core/Binder/TryFlow.cs` exposes the production
`Binder.BindTryStatement(Node)` entry and internal binder state to this
assembly only.

The candidate side parses sixteen TypeScript fixtures with the production C#
parser, initializes the real `Binder`, assigns the `TryStatement` flow slot as
the main binder dispatcher does, and invokes `BindTryStatement` directly because
`BindSourceFile.cs` is owned by the parallel main-dispatch slice. The oracle
copies the pinned upstream `internal/binder` sources into a temporary module,
adds `oracle/harness.go` inside that package, parses the same fixtures with the
upstream Go parser, invokes the upstream unexported `bindTryStatement`, and
serializes both graphs for exact line-by-line comparison.

Apache-2.0 modifications: independent Go differential harness and invariants
for the TypeScriptCS try/catch/finally control-flow slice.

## Coverage

- `try`/`catch`, `try`/`finally`, and `try`/`catch`/`finally` forms, including
  empty blocks, no catch binding, and mutations that feed exception targets.
- Exception target handoff from try to catch, then from catch to an outer
  exception target, and restoration of saved return and exception targets.
- Returns from try, catch, and finally; throws; and unreachable finally exits.
- Labeled break and continue from try, catch, and finally regions, including
  active-label referenced state and restoration of enclosing break/continue
  targets.
- Normal, return, and exception `ReduceLabel` projections across finally,
  including synthetic data target identity, reduced antecedent contents, and
  the three-way reduction scenario; unreachable finally blocks add no
  reductions.
- Complete reference-identity flow graphs rooted at binder state and AST flow
  slots, with deterministic node IDs, `FlowFlags`, antecedents, list ordering,
  AST node flow slots, node flags, and UTF-8 byte ranges.

## Run

From the repository root:

```powershell
dotnet build eng/verify/bindtry/BindTryVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/bindtry/bin/Release/net11.0/BindTryVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal/binder
```

The Go oracle runs with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and
`GOPROXY=off`. The temporary module is removed after the run; the upstream tree
is only read.
