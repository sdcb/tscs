# Checker type-node verifier

Source: microsoft/TypeScript v7.1.2, commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`.reference/TypeScript/tsc/internal/checker/checker.go`.
Apache-2.0 modifications: standalone differential verification for TypeScriptCS.

This project references the real `TypeScriptCS.Core` project and uses the exact
`InternalsVisibleTo("CheckTypeNodesVerifier")` grant beside `Checker/TypeNodes`.
It parses and, where symbols are required, binds real source text through the
production `ParseSourceFile` and `BindSourceFile` paths, then compares the C#
type-node slice against the pinned upstream Go implementation through a
temporary `-overlay` hook. Nothing is written under the upstream tree.

Coverage includes primitive keywords, literal types (strings, templates,
numbers including signed forms, bigints, booleans, and null), unions,
intersections, parenthesized types, readonly operators, nullable and optional
types, type predicates, conditional and infer type nodes, and unique symbol
type operators. Template literal type coverage compares literal text segments,
placeholder types, flags and kinds, allocation order, UTF-8 source spans,
cache identity, literal collapse, multiple spans, nested templates, and Unicode
text. Conditional coverage includes eager true/false selection,
`any` branch unions, nested false-branch folding, parenthesized delegation,
deferred generic conditionals, tuple-based deferred conditionals, nested
generic conditionals, infer-node resolution, and root cache identity. Unique
symbol coverage includes eligible `const` variables (including ambient,
exported, and parenthesized annotations), readonly interface members, static
readonly class properties, and ineligible aliases, mutable or non-static
declarations, `let`, non-symbol operand, and destructuring bindings. Indexed
access and `keyof` coverage dispatches through the top-level type-node switch
for literal, optional, numeric, union-key, index-signature, Unicode, generic
deferred, any, unknown, and union cases, comparing `Index` and `IndexedAccess`
targets, flags, constraints, aliases, allocation counts, and node-link cache
identity. Tuple coverage includes empty, required, nested,
composite-element, readonly, optional, rest, named, and normalized rest/optional
shapes, with observations for target identity, instantiation caches, synthesized
member symbols, length types, element metadata, and UTF-8 source spans. Locally
bound type-parameter coverage includes type aliases, function parameters and
returns, nested scopes, class and interface members, tuple elements, unions,
declared-type links, and identity with the resolved `TypeReference` node. Both
strict and loose null checking retain literal value and allocation-order checks.
Tuple construction and normalization are reused from the production
`Checker/Types/TupleTypes.cs` slice, including variadic tuple elements.

Deferred-reference coverage binds tuple aliases, mutable and readonly array
aliases, and generic named references whose right-hand sides are deferred by the
upstream rules. The differential transcript observes the allocated reference,
node/mapper/alias metadata, target identity, delayed type-argument resolution,
argument cache identity, repeated node identity, allocation counts, and the
distinct reference and argument arrays created for separate aliases that share
one target. Array cases bind minimal `Array<T>` and `ReadonlyArray<T>` interface
declarations and initialize them through the production
`EnsureArrayLiteralGlobalTypes` path; no substitute array target is constructed
in the verifier. The Go oracle performs the same symbol seeding and global
lookup, then calls the real `getTypeFromArrayOrTupleTypeNode`,
`createDeferredTypeReference`, and `getTypeArguments` implementations.

Mapped-type coverage dispatches a bound `MappedType` node through the top-level
`GetTypeFromTypeNode` switch and verifies the mapped object flags, constraint,
and repeated node identity through the shared `Checker/MappedTypes` entry.

Object and signature coverage includes empty, property, readonly, callable,
multi-call, indexed, nested, and alias-hosted type literals; generic, nested,
`this`-parameter, concrete, and abstract function/constructor type nodes; and
type aliases whose RHS carries alias metadata. Bound observations include
object symbols and aliases, member-resolution deltas, ordered properties with
optionality and resolved types, call and construct signatures with parameters,
type parameters, spans, and return annotations, and index signatures with key,
value, readonly state, and UTF-8 spans. Member, signature, and index-signature
resolution reuses the production `Checker/ObjectTypes` and `Checker/Signatures`
implementations.

The bound fixtures now exercise the same shared `GetTypeFromTypeNode` ->
`GetTypeFromTypeReference` path used by `Checker/Symbols`. Additional local
checks cover a missing named reference and its deduplicated `2304` diagnostic,
a non-generic type-parameter reference and its `2315` diagnostic, and an
interface reference resolved through initialized global symbols with cached
type identity.

The Go oracle initializes the real name resolver, symbol comparator, relation
state, cached-type maps, and permissive/restrictive mappers from the standalone
checker state for bound fixtures, and shares the empty type-literal singleton
and indexed-access base sentinel setup with the C# verifier. Tuple fixtures
remain parse-only so the C# and Go
checkers execute the same eager path for the ordinary tuple matrix. Unbound
array types and rest-only tuples still fail explicitly when no global array
targets are initialized; deferred array cases use the bound declarations and
production initialization path described above. Conditional inference contexts
still fail explicitly with
`NotSupportedException`. Circular type-argument fallback diagnostics are ported
with `GetTypeArguments`, while the current differential fixtures exercise the
acyclic lazy-resolution and cache paths. Nested named
references in composite nodes such as unions now reach the same shared
TypeReference path. Structured variadic normalization cases owned by
`TupleTypes` retain that slice's explicit failures. Lazy signature return-type
resolution and function-valued property symbol types remain owned by the
`Signatures` and `Symbols` slices.

Unique symbol names use the exact upstream
`InternalSymbolNamePrefix + "@" + symbol.Name() + "@" + GetSymbolId(symbol)`
encoding. The differential transcript normalizes only the trailing global
symbol-ID counter to `<id>`, because the standalone C# and Go link stores can
reserve different numbers of high-range ID blocks before the same fixture;
local C# checks assert the complete encoded name, symbol ownership, distinct
per-symbol identity, and cache stability. Unique-symbol fixtures also compare
symbol flags, unique-type flags and kinds, strict/loose behavior, allocation
counts, and eligible versus ineligible declaration outcomes.

Build and run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet build eng/verify/checktypenodes/CheckTypeNodesVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
pwsh eng/verify/run.ps1 -Name checktypenodes -UpstreamRoot .reference/TypeScript/tsc/internal -Configuration Release
```

Only expression forms used directly as literal-type operands are handled in
the type-node slice. General expression checking, unbound array target
initialization, and the remaining type-node families are deferred to their
owning slices. Name lookup shared with `Checker/Symbols` delegates to the
integrated `Checker/NameResolution` resolver.
