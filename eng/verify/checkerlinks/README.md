# Checker links verification

Apache-2.0 modifications: standalone verification documentation for the
TypeScriptCS checker links slice.

This verifier references the real `TypeScriptCS.Core` project and exercises the
production sources under `src/TypeScriptCS.Core/Checker/Links/` together with
the checker link data contracts in `src/TypeScriptCS.Core/Checker/Types/Links.cs`.
A narrow `InternalsVisibleTo("CheckerLinksVerifier")` declaration in the links
module grants access to the internal link data and store types.

The verifier builds a deterministic C# transcript using the strong
`TypeNodeLinks`, `ValueSymbolLinks`, `NodeLinks`, `AliasSymbolLinks`, and
`ClearableMap<T>` contracts. It uses a temporary Go overlay to add the oracle
harness to the pinned upstream `checker` package, directly exercising
`Checker.typeNodeLinks`, `Checker.valueSymbolLinks`, and `clearableMap`, then
compares every transcript line. The temporary directory is deleted after
execution and the upstream tree remains read-only.

Additional C# checks cover lazy strong link-object allocation, default field
initializers, reference identity, nil versus empty slices and maps, NodeId and
SymbolId identity, page-range boundaries, sparse link-store fallback, nullable
map values, exact growth thresholds, and constant-time clearing behavior.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkerlinks -UpstreamRoot ../upstream/tsc/internal
```

The manifest declares the pinned inputs under
`.reference/TypeScript/tsc/internal`. Go runs offline with `GOTOOLCHAIN=go1.27.4`,
`GOWORK=off`, and `GOPROXY=off`.
