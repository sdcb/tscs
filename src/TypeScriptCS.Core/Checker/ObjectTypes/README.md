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
  member resolution, explicit index-signature extraction, and the central
  `ResolveStructuredTypeMembers` dispatch.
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
- interface `extends`-clause resolution and tuple base types;
- anonymous function/class/enum/module export-member combinations;
- deferred synthetic write types, accessor write types, and pattern-literal
  placeholder analysis owned by template/string-mapping slices.

`Relations/StructuredRelations.cs` still exposes temporary `*ForRelation`
member-query wrappers. A follow-up change in that directory can delegate
resolution and property/signature/index lookup to
`ResolveStructuredTypeMembers`, `GetPropertiesOfType`, `GetPropertyOfType`,
`GetLayoutPropertiesOfType`, `GetTypeOfPropertyOfType`,
`GetSignaturesOfType`, and `GetIndexInfosOfType`, coalescing nullable slices to
empty arrays where the relation callers require non-null results. Those files
are intentionally unchanged by this slice.

`eng/verify/checkobject` differentially compares this slice with the pinned Go
checker through a temporary overlay. It covers 142 observations, including all
boolean observations as positive assertions, and leaves the upstream directory
read-only.

`eng/verify/checkcomputed` differentially verifies computed property name
checking, late-bound member and index-signature tables, accessor merging,
duplicate conflicts, and TS2464 diagnostics through the real checker and a
temporary Go overlay. It also accepts locked Vue and Hono corpus roots and
reports unsupported containers explicitly.
