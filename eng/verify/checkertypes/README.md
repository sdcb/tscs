# Checker type core verification

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`) for the TypeScriptCS port.

This verifier exercises the checker type contract against the real
`TypeScriptCS.Core` assembly and the pinned Go `checker` package. It covers:

- 32-bit `TypeId` and `SignatureId` storage and wrapping checker counters.
- All 20 concrete casts, all embedded-base casts, reference identity, mutation
  independence, and invalid-cast failures.
- `Type`, `TypeBase`, intrinsic, literal, unique symbol, object, tuple,
  interface, union, intersection, index, template, string-mapping, substitution,
  type-parameter, and conditional storage contracts.
- Literal value formatting for strings, numbers, booleans, bigint, enum nils,
  escapes, Unicode, and panic behavior.
- Strict and loose primitive singleton initialization, widening copies,
  boolean fresh/regular links, and token-for-token upstream allocation order.
- String, finite-number, negative-zero, NaN, canonical bigint, enum string,
  enum number, and enum NaN interning caches, including matching-plain lookups.
- Fresh/regular literal conversion, literal and unit guards, comparison base
  types, and self-contained literal/unique-symbol widening.
- Primitive/literal union construction, stable `CompareTypes` ordering,
  identity deduplication, union flattening, never/missing/nullable normalization,
  redundant literal removal, `any`/`unknown`/wildcard/error absorption, strict
  versus loose null handling, boolean union registration, and both union cache
  layers with repeated-identity checks.
- Full `CompareTypes` ordering for instantiation expressions, eager and deferred
  references by node parent/source position and mapper, anonymous/reverse-mapped/
  mapped object types, conditional types, and `Simple`/`Array`/`Merged` mapper
  structure with non-comparable kind collapse and nil ordering, including
  cross-file node ordering by checker `FileIndexMap` with missing-index fallback,
  same-parent/same-file byte-position ordering, type-ID tie-breaking, lazy
  mapper evaluation, and reverse-input union identity/member-order stability.
  Conditional types reuse the same node, mapper, and file-index ordering before
  falling back to type IDs, with shared-root mapper precedence, node precedence
  over conflicting mappers, cross-file ordering, and stable conditional unions.
- Intersection construction and caching with insertion-order preservation,
  nested intersection flattening, duplicate removal, literal regularization,
  disjoint-domain and unit-conflict `never` reduction, `unknown` filtering,
  supertype removal plus `NoSupertypeReduction`, `missing`-to-`undefined`
  normalization, alias/flag cache keys, primitive-union intersection, union
  distribution/cross-products, and undefined/null union specializations.
- `MapType`/`MapTypeEx` and regular literal mapping of union constituent lists.
- Eager `TypeReference` creation and per-target instantiation caching via the
  shared `CacheHashKey`, argument-order isolation, object-flag propagation,
  nil-versus-empty argument lists, tuple/interface targets, reference cloning,
  empty-generic erasure, and resolved type-argument access.
- On-demand `GetTypeArguments` resolution for deferred named, array, and tuple
  references: outer/local/default argument ordering, mapper application,
  shared cache and argument identity, nil-node behavior without eager error-type
  access, shared type-resolution cycles with TS4109 diagnostics, and reuse by
  relation normalization for both deferred references and interface origins.
- Synthesized tuple targets and references, including key streams for
  required/optional/rest/variadic flags, readonly suffixes, labeled node IDs,
  per-element and `length` symbols, union literal lengths, `thisType`
  constraints, prepopulated self-instantiation entries, cache identity,
  element-slice helpers, and rest element extraction.
- Tuple normalization across strict, loose, and exact-optional modes:
  optional `undefined`/`missing` unions, optional-before-required promotion,
  rest-region collapsing, variadic `any`/generic/tuple/array/error branches,
  cross-product union distribution, shared normalized targets, tuple-reference
  ordering in `CompareTypes`, and explicit failures for diagnostic limits or
  unresolved indexed-access/assignability branches.
- Type-parameter constraints and defaults, constraint chains, union/intersection
  base constraints, circular constraint handling, index and substitution base
  constraints, distributed parameters, this-type predicates, actual type
  variables, and minimum type-argument counts through the shared
  `Checker/Signatures` helper contract.
- Declaration-backed and inferred type-parameter constraints: explicit
  constraint nodes, `any` normalization for regular and mapped parameters,
  instantiated-target mapper propagation, deferred type-reference constraint
  inference with effective argument selection, self-constraint suppression,
  multiple-declaration intersection, `omitTypeReferences`, rest parameters,
  rest and named-tuple rest types, template-literal spans, mapped key types,
  mapped conditional constraints, and the upstream parenthesis boundary.
- Mapper kinds (`Simple`, `Array`, `ArrayToSingle`, `Deferred`, `Function`,
  `Merged`, `Composite`), factories, prepend/append mapping, non-distributed
  mapping, and mapper cache composition.
- Eager type-reference, union/intersection, union-alias, tuple-reference, tuple
  target, optional/rest normalization, variadic tuple distribution, and
  substitution, index, indexed-access, template-literal, and conditional
  instantiation; primitive/literal substitution assignability
  and type-variable relation reduction to the base type, substitution, or
  intersection; NoInfer and generic substitution
  caching; `CouldContainTypeVariables`; active mapper recursion caches and
  counters; permissive/restrictive instantiation caches; generic object/index
  flags.
- Object instantiation for anonymous object shells, instantiation-expression
  objects, deferred references, and mapped targets dispatched through the
  production `InstantiateType` worker to `InstantiateMappedType`:
  lazy outer-parameter discovery and syntactic reference filtering, outer-parameter
  mapping through composite mappers, target/mapper/alias links,
  identity cache prepopulation, instantiation key byte streams, cache reuse,
  propagating alias flags, and deferred target/node/mapper/alias creation.
  The mapped worker checks cover result identity, object flags, target,
  composite outer mapping, cloned iteration-parameter target, and cache reuse.
- `IndexInfo` single and list instantiation, preserving key types, readonly and
  declaration identity, component slices, nil-versus-empty lists, and rejecting
  stale synthetic index symbols on newly instantiated entries.
- Shared `Checker.Links.CacheHashKey` and upstream key-builder byte streams for
  type-list, alias, origin, union, and intersection caches. The shared 128-bit key is filled
  with deterministic FNV-1a over those bytes until the external xxh3 digest is
  available; cache equality and reference identity are verified against Go.
- Value/type symbol links, lazy extra allocation, node links, nil aliases,
  `TypePredicate`, `IndexInfo`, and nil-versus-empty slice behavior.

The Go oracle is compiled with Go 1.27.4 (`GOWORK=off`, `GOPROXY=off`) using a
temporary `-overlay` JSON file. The overlay adds `oracle_hook.go` to the upstream
`checker` package only in the Go build's virtual filesystem, so the hook can call
the real unexported constructors without modifying the read-only upstream tree.
No reflection or dynamic code is used by the C# verifier.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet build eng/verify/checkertypes/CheckerTypesVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet eng/verify/checkertypes/bin/Release/net11.0/CheckerTypesVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The temporary module is created under the system temp directory and removed
after the run.

## Deferred dependency seams

The following members require types owned by later checker slices and remain
extension points on the partial classes:

- The `Type.Mapper()` accessor used by conditional and mapped-template
  factories; mapper storage already exists on `ValueSymbolLinks`, `ObjectType`,
  `LazyState`, `TypeParameter`, and `ConditionalType`.
- `CacheHashKey`-backed instantiation maps on `TypeAliasLinks` and
  `ConditionalRoot`; `ObjectType.Instantiations` is implemented.
- `NewAnonymousType`, structured member resolution, property/signature lookup,
  and lazy instantiated-symbol materialization remain owned by later checker
  slices. Signature extras, instantiation, and `SignatureLinks` are complete.
- `Ast.EntityName`-backed JSX factory fields on `SourceFileLinks` and the
  evaluator-backed `EnumMemberLinks` model.
- Remaining widening and comparison base-type union branches await mapper and
  declared-enum slices. Enum-like base resolution awaits declared enum symbol
  links.
- `CompareTypes` ordering covers primitive/literal types, eager and deferred
  references, synthesized tuple targets, instantiation expressions,
  anonymous/reverse-mapped/mapped objects, conditionals, and structural mapper
  ordering with non-comparable kind collapse, including cross-file nodes ordered
  by Program file index with missing-index fallback, type-ID tie-breaking, lazy
  mapper evaluation, and reverse-input union identity/member-order stability.
  Template literal union matching, constrained type-variable reduction, and
  subtype reduction fail explicitly until their dependency slices are available.
- Intersection normalization for object types, empty anonymous objects,
  template literal matching, relation-based type-variable constraints, and
  cross-product sizes at the diagnostic limit fails explicitly until those
  slices are available.
- Deferred reference creation and instantiation discover and cache outer type
  parameters on first use, including filtering by syntactic references to
  parameters in scope. Bound type-alias metadata and distributive conditional
  context lookup use the shared symbol helpers. Mapped-target instantiation
  through the production worker dispatches to `InstantiateMappedType` and is
  compared directly with Go. Reverse-mapped inference, string-mapping
  instantiation, and mapped/generic-tuple/template/string-mapping/indexed-access
  base constraints still fail explicitly.
- Tuple normalization branches that need general indexed-access interning or
  structured assignability, the 10,000-element tuple diagnostic, and the
  100,000-element union cross-product diagnostic fail explicitly until their
  dependency slices exist. String-mapping instantiation remains an explicit
  failure.
  Substitution relation reduction supports primitive/literal and type-variable
  relations; structured-object relation fallback still fails explicitly.
  Instantiation-depth diagnostics remain explicit failures.
- Cache key digest values use 128-bit FNV-1a rather than xxh3; logical key
  equivalence and cache identity are preserved, but raw digest words are not
  expected to equal xxh3 output.
- Composite primitive built-ins such as `stringOrNumberType`,
  `templateConstraintType`, anonymous objects, and signatures remain owned by
  their corresponding checker slices.
