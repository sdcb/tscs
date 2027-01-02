# CheckAliasVerifier

Apache-2.0 modifications: this standalone verifier exercises the
`Checker/AliasResolution` slice against the pinned TypeScript v7.1.2 Go
implementation. It writes one real multi-file fixture, loads it through
`ProgramGraphLoader`, binds the loaded source files with the repository Binder,
and resolves aliases through imported module nodes and real export symbol tables.

The same fixture is compiled by the Go oracle with `compiler.NewProgram` and
`checker.NewChecker` through a temporary overlay; the read-only upstream tree is
never modified. Each probe compares immediate targets, resolved target symbols,
declaration lists, parent links, flags, type-only markers, and exact UTF-8 node
ranges. Extra C# assertions verify reference identity across named imports,
default exports, local re-exports, chained re-exports, `export *`, type-only
chains, missing targets, and cycles, along with alias-link cache identity. The
fixture also covers exact ambient modules, best-match pattern ambient modules,
ambient and external-module augmentations, `export =` class/function/variable
namespaces, internal import-equals, missing node-core failures, and transient
module-symbol clones for namespace imports. Missing default and `export =`
export-assignment expressions verify the upstream checked-expression alias
fallback through the shared unknown symbol, while a namespace-contained export
assignment verifies the upstream null immediate-target bail-out. Each new case
is compared against the real Go checker oracle.

Run it from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkalias -Upstream .reference/TypeScript/tsc/internal
```

The verifier assembly is `CheckAliasVerifier`.
