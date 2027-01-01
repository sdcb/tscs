# Checker signatures verification

Apache-2.0 modifications for the TypeScriptCS port of `microsoft/TypeScript`
v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). This verifier
references the real `TypeScriptCS.Core` project and compares the production
sources under `src/TypeScriptCS.Core/Checker/Signatures/` with the pinned
upstream Go checker package.

The differential transcript covers signature identity and wrapping counters,
raw and public signature flags, lazy `SignatureExtra` allocation, predicate
sentinel encoding, null-versus-empty slices, structured-type call and construct
signature layouts, signature node links, rest and optional declaration helpers,
minimum type-argument counts, and type-argument arity checks.

The Go oracle is built with a temporary `-overlay` file that adds
`oracle_hook.go` to the upstream `checker` package only in the Go build's
virtual filesystem. The temporary module is removed after execution, and the
upstream tree remains read-only. Go runs offline with `GOTOOLCHAIN=go1.27.4`,
`GOWORK=off`, and `GOPROXY=off`.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name signatures -UpstreamRoot ../upstream/tsc/internal
```

The verifier uses `SignaturesVerifier` as its unique assembly name and accesses
production internals through the dedicated `InternalsVisibleTo` declaration in
the signatures module.

## Deferred dependency seams

The following upstream members depend on checker infrastructure owned by other
slices and are intentionally not replaced with local stand-ins:

- `Signature.mapper` and mapper-preserving `cloneSignature` wait for `TypeMapper`.
- Tuple-aware `getParameterCount`, `getMinArgumentCountEx`, and
  `hasEffectiveRestParameter` wait for the real `getTypeOfSymbol` / type-relation
  slice.
- `getSignatureFromDeclaration` waits for contextual typing, name resolution,
  and declaration-to-type helpers.
- `newCallSignature` waits for a checker-owned AST `NodeFactory`.
