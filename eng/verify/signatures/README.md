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
minimum type-argument counts, type-argument arity checks, parameter counts,
effective rest parameters, minimum argument-count caching and flags, tuple
parameter labels, nameable declaration selection, signature matching and
syntactic arity checks, composite signature traversal, and dot-dot-dot token
detection. It also covers signature cloning and union metadata replacement,
generic type-parameter mapper preparation, signature instantiation caching,
erasure and base-signature construction, instantiated symbol identity and flags,
and syntactic this-less declaration checks.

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

- `getSignatureInstantiation`, `fillMissingTypeArguments`, and canonical
  signatures wait for resolved type-parameter defaults, empty-object identity,
  and inferred return-signature helpers (`getSingleCallOrConstructSignature`,
  `getReturnTypeOfSignature`, and `getOrCreateTypeFromSignature`).
- Fresh instantiated type parameters carry their combined `TypeMapper`, and
  instantiated parameter symbols carry `CheckFlags.Instantiated` plus their
  `ValueSymbolLinks.Target` and `Mapper`. Lazy `getTypeOfInstantiatedSymbol` and
  instantiated type-parameter constraint/default resolution still wait for the
  symbol-type and type-parameter slices; declaration-backed constraints are not
  guessed locally.
- Parameter helpers read already-resolved types from the real
  `ValueSymbolLinks.ResolvedType` store. Lazy `getTypeOfSymbol` and
  `getTypeOfParameter` resolution, including optionality insertion, waits for
  the symbol/declaration type resolver slice; an unresolved parameter throws
  `NotSupportedException` instead of guessing a type.
- Arbitrary non-prefix rest positions, `getRestTypeAtPosition`,
  `getRestOrAnyTypeAtPosition`, `getEffectiveRestType`, `getNonArrayRestType`,
  and effective tuple slicing wait for indexed-access and array/tuple factory
  support. `getMinArgumentCountEx` only reads required tuple prefix positions,
  which are already present in resolved tuple type arguments.
- `compareSignaturesRelated`, `instantiateSignatureInContextOf`, and
  `combineUnionOrIntersectionMemberSignatures` wait for inference-context,
  effective-rest, `newSymbolEx`, and array-creation slices.
- `getSignatureFromDeclaration` waits for contextual typing, name resolution,
  declaration-to-type helpers, and AST symbol attachment.
- `newCallSignature` waits for a checker-owned AST `NodeFactory`.
