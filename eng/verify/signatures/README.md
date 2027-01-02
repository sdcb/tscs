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
IIFE trailing optionality, parameter/return annotations resolved through
TypeNodes, and explicit identifier, `this`, and assertion type predicates.

The signature-relation transcript also covers `IsSignatureAssignableTo` and
`CompareSignaturesRelated`: identity, top signatures, strict arity, optional and
rest parameters, array and fixed/optional tuple rest parameters, this-type
variance, strict function type variance and method exemptions, parameter
contravariance, return covariance and `void`/`any` short-circuits, bivariant and
strict callback recursion, type-predicate comparison, and captured diagnostic
message codes and arguments. Computed accessor declarations are compared with Go
after primitive-type initialization. Four intentionally unsupported declaration
branches and three unsupported signature-relation branches are checked for
explicit `NotSupportedException` failures.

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
  and inferred return-signature helpers (`getSingleCallOrConstructSignature`
  and `getOrCreateTypeFromSignature`). Consequently, `CompareSignaturesRelated`
  fails explicitly when a generic source signature differs from the target and
  needs `getCanonicalSignature` plus `instantiateSignatureInContextOf`.
- Fresh instantiated type parameters carry their combined `TypeMapper`, and
  instantiated parameter symbols carry `CheckFlags.Instantiated` plus their
  `ValueSymbolLinks.Target` and `Mapper`. Lazy `getTypeOfInstantiatedSymbol` and
  instantiated type-parameter constraint/default resolution still wait for the
  symbol-type and type-parameter slices; declaration-backed constraints are not
  guessed locally.
- Signature parameter helpers resolve through the real `getTypeOfSymbol` and
  `getTypeOfParameter` contracts, including optionality insertion and TypeNodes
  annotations. Contextual typing for unannotated parameters remains owned by the
  Symbols slice and fails explicitly there when unsupported.
- Fixed-array rest parameters, fixed and optional tuple rest parameters,
  `GetEffectiveRestType`, `GetNonArrayRestType`, `TryGetTypeAtPosition`,
  `GetRestTypeAtPosition`, and `GetRestOrAnyTypeAtPosition` now cover the
  supported indexed-access subset and are shared with `Checker/Calls`.
  Generic variadic tuple elements (`...T`) fail explicitly because their
  trailing fixed positions need the complete generic tuple slicing slice.
  `GetMinArgumentCountEx` still handles only required tuple prefix positions and
  rejects other non-prefix rest positions explicitly.
- `CompareSignaturesRelated` and `CompareTypePredicateRelatedTo` are ported for
  the supported domain. `instantiateSignatureInContextOf` and
  `combineUnionOrIntersectionMemberSignatures` remain deferred to the
  inference-context slice.
- `getSignatureFromDeclaration` consumes real bound AST symbols and TypeNodes
  type-parameter identities. Untyped JavaScript contextual signatures,
  property-flavored parameter `resolveName` (such as parameter properties),
  unbound declarations, and JSDoc full-signature type lookup fail explicitly.
  Computed declaration names use the shared computed-property checks after
  primitive-type initialization. Constructors reuse the bound containing class
  declarations' local type-parameter identities; general `getMergedSymbol` and
  `getDeclaredTypeOfClassOrInterface` construction remain in the Symbols/Types
  slices.
- The shared `Symbols` `GetReturnTypeOfSignature` now covers pre-resolved
  returns, instantiated target signatures, composite intersections, explicit
  TypeNode annotations, the missing-body `any` case, call-chain optional markers,
  and circular return-type diagnostics. Composite union subtype reduction waits
  for `Checker/Types`; function-body return inference, constructor return types,
  unannotated accessor setter lookup, and JavaScript full-signature lookup fail
  explicitly.
- `GetTypePredicateOfSignature` covers resolved predicates, target/composite
  propagation, explicit `TypePredicateNode` annotations (including `this` and
  `asserts`), and the no-predicate sentinel. Predicate inference from an
  unannotated function body fails explicitly.
- `GetSingleCallSignature` delegates object member resolution to the mainline
  `ObjectTypes` contract (`ResolveStructuredTypeMembers` and `HasProperties`).
  Property-free single-call objects are supported, while arrays, tuples, and
  objects with properties, index signatures, or construct signatures are
  rejected by the same gates as upstream. Mapped/reverse-mapped and unsupported
  anonymous function, class, enum, and module member resolution fail explicitly
  in the owning `ObjectTypes` slice. Callback parameter facts
  special-case only `IsUndefinedOrNull` for object types to match upstream's
  early exit; nullable unions containing object types still require the object
  type-facts slice.
- `compareSignaturesRelated` reporting for an identifier/`this` target
  predicate whose source has no predicate requires full `signatureToString`
  output; with `reportErrors: true` that single diagnostic branch fails
  explicitly, while the relation result with error reporting disabled is
  faithfully `false`.
- `newCallSignature` waits for a checker-owned AST `NodeFactory`.
