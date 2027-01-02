# Checker/ObjectTypes

Apache-2.0 modifications: this directory ports object-type member resolution,
property enumeration, index-signature queries, and structured object access from
the pinned Microsoft TypeScript v7.1.2 Go compiler. The upstream source is
`.reference/TypeScript/tsc/internal/checker/checker.go`, `types.go`, and
`utilities.go` at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

The implementation extends the existing checker partial classes without
redeclaring fields or helpers owned by other slices:

- `StructuredTypeMembers.cs` ports `getMember`, `getMembers`, `getPropertyAt`,
  `getProperties`, `hasProperties`, and `getLazyState` from the Go structured
  type model. Property slots preserve lazy materialization and symbol identity.
- `Checker.ObjectTypes.cs` ports apparent property/signature/index queries,
  union/intersection property enumeration, member/value filtering, declared
  member resolution, explicit index-signature extraction, the central
  `ResolveStructuredTypeMembers` dispatch, and the interface branch of
  `getBaseTypes`/`resolveBaseTypesOfInterface`. Interface heritage elements use
  the shared real `GetTypeFromTypeNode` path, including cached type-reference
  symbol resolution, generic type arguments and `this` substitution, alias and
  intersection base types, error-type filtering, base reachability checks,
  circular-base diagnostics, and base-type cache publication.
- `Checker.ObjectTypeMembers.cs` ports object-reference resolution, member
  layout creation/caching, anonymous type-literal resolution, and apparent-type
  resolution.
- `Checker.UnionObjectTypes.cs` ports synthetic union/intersection properties,
  access and readonly flag propagation, deferred constituent recording, and
  union and intersection index merging.
- `Checker.ComputedProperties.cs` ports computed property name checking,
  late-bound member and computed index-signature resolution, declaration flag
  merging, duplicate-name diagnostics, and the shared late-binding member and
  export tables. It reuses the existing index-info, object-literal, symbol,
  type, and diagnostic helpers from the adjacent partial classes.

Ordering follows the Go source: member tables keep insertion order, resolved
properties sort with the shared checker symbol comparator, declared members
precede inherited members, and inherited duplicates retain the first slot.
Constructor identities, 32-bit layout/member counters, check flags, symbol
identity sharing, and serialized member-layout keys are retained.

The slice reuses the merged mainline implementations instead of duplicating
them: `AliasResolution` supplies `ModuleSymbolLinks` and alias flag resolution;
`SignatureInstantiation` supplies `InstantiateSymbol`,
`InstantiateSignatures`, and this-less analysis; `Checker.SignatureDeclarations`
supplies declaration signature construction; `Types/InstantiationTypes`
supplies index-info instantiation; `Relations/StructuredRelations` supplies
modifier, readonly, target-symbol, property-comparison, reserved-name, static
private-name, and object-literal helpers; and `Expressions/TemplatesAndContext`
supplies pattern-literal classification. `GetBaseTypes` delegates class symbols
to the shared `Checker/ClassChecking` base-type resolver, so object member
resolution observes the same constructor lookup, circularity tracking, and
resolved-base cache as class checking.

Branches whose owning checker services remain incomplete throw
`NotSupportedException` rather than manufacturing partial results:

- mapped-type and reverse-mapped-type member resolution;
- tuple base types;
- anonymous function/class/enum/module export-member combinations;
- deferred synthetic write types, accessor write types, and pattern-literal
  placeholder analysis owned by template/string-mapping slices.

Interface base resolution delegates circularity bookkeeping to the shared
`ClassChecking` type-resolution stack, whose `ResolvedBaseTypes` entries retain
upstream push/pop ordering and cycle-result propagation. Constrained type
parameters whose constraint declaration must be resolved still stop at the
explicit boundary in `Types/TypeParameters.cs`; unconstrained type parameters
and all named object, intersection, and same-file alias bases are resolved.
Cross-module interface bases require a Program graph through the existing
`AliasResolution` attachment API.

`Relations/StructuredRelations.cs` still exposes temporary `*ForRelation`
member-query wrappers. A follow-up change in that directory can delegate
resolution and property/signature/index lookup to
`ResolveStructuredTypeMembers`, `GetPropertiesOfType`, `GetPropertyOfType`,
`GetLayoutPropertiesOfType`, `GetTypeOfPropertyOfType`,
`GetSignaturesOfType`, and `GetIndexInfosOfType`, coalescing nullable slices to
empty arrays where the relation callers require non-null results. Those files
are intentionally unchanged by this slice.

`eng/verify/checkobject` differentially compares this slice with the pinned Go
checker through a temporary overlay. The original 142 observations cover
ordered members, lazy references, index queries, apparent types, signatures,
and Object/Function augmentation; 16 real parser/binder interface fixtures add
324 observations for base ordering, generic and `this` substitution, qualified
symbols, alias intersections, type parameters, invalid bases, missing names,
self/indirect cycles, diamonds, merged declarations, class bases, strict-null
type arguments, inherited properties, cache identity, and diagnostics.

With the locked Vue and Hono roots supplied, the same Go process compares 56 of
74 Vue interface candidates and 54 of 68 Hono candidates, producing 28,014
total observations. The 32 skipped candidates all require cross-module alias
resolution through `Checker.AttachProgramGraph`, which is outside this slice.
For nested intersection constituents the verifier omits only the
`MembersResolved` cache bit from object-flag display because the adjacent
`Relations.GetReducedType` slice still lacks upstream property-never probing;
top-level object flags and all semantic type, symbol, order, identity, and
diagnostic fields remain strictly compared. Primitive-keyword `extends string`
diagnostic selection also remains owned by the incomplete `NameResolution`
slice, while alias-to-primitive invalid bases compare exactly.

`eng/verify/checkcomputed` differentially verifies computed property name
checking, late-bound member and index-signature tables, accessor merging,
duplicate conflicts, and TS2464 diagnostics through the real checker and a
temporary Go overlay. It also accepts locked Vue and Hono corpus roots and
reports unsupported containers explicitly.
