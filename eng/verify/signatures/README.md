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
and syntactic this-less declaration checks. Real `ParseSourceFile` and Binder
fixtures cover ordinary functions, methods, arrows, constructors, call and
construct signatures, function and constructor types, explicit `this`
parameters, accessor this-parameter propagation, rest/optional/default ordering,
IIFE trailing optionality, and parameter/return annotations resolved through
TypeNodes. Four intentionally unsupported declaration branches are also checked
for explicit `NotSupportedException` failures.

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
- Signature parameter helpers now resolve through the real `getTypeOfSymbol`
  and `getTypeOfParameter` contracts, including optionality insertion and
  TypeNodes annotations. Contextual typing for unannotated parameters remains
  owned by the Symbols slice and fails explicitly there when unsupported.
- Arbitrary non-prefix rest positions, `getRestTypeAtPosition`,
  `getRestOrAnyTypeAtPosition`, `getEffectiveRestType`, `getNonArrayRestType`,
  and effective tuple slicing wait for indexed-access and array/tuple factory
  support. `getMinArgumentCountEx` only reads required tuple prefix positions,
  which are already present in resolved tuple type arguments.
- `compareSignaturesRelated`, `instantiateSignatureInContextOf`, and
  `combineUnionOrIntersectionMemberSignatures` wait for inference-context,
  effective-rest, `newSymbolEx`, and array-creation slices.
- `getSignatureFromDeclaration` consumes real bound AST symbols and TypeNodes
  type-parameter identities. Untyped JavaScript contextual signatures,
  property-flavored parameter `resolveName` (such as parameter properties),
  late-bindable computed names, and JSDoc full-signature type lookup fail
  explicitly. Constructors reuse the bound containing class declarations'
  local type-parameter identities; general `getMergedSymbol` and
  `getDeclaredTypeOfClassOrInterface` construction remain in the Symbols/Types
  slices. `getReturnTypeOfSignature`, return-body inference, and type-predicate
  resolution are still deferred, so signatures keep `resolvedReturnType` and
  `resolvedTypePredicate` null exactly as upstream initially constructs them.
- `newCallSignature` waits for a checker-owned AST `NodeFactory`.
