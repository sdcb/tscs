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
types, and type predicates. Tuple coverage includes empty, required, nested,
composite-element, readonly, optional, rest, named, and normalized rest/optional
shapes, with observations for target identity, instantiation caches, synthesized
member symbols, length types, element metadata, and UTF-8 source spans. Locally
bound type-parameter coverage includes type aliases, function parameters and
returns, nested scopes, class and interface members, tuple elements, unions,
declared-type links, and identity with the resolved `TypeReference` node. Both
strict and loose null checking retain literal value and allocation-order checks.
Tuple construction and normalization are reused from the production
`Checker/Types/TupleTypes.cs` slice, including variadic tuple elements.

The bound fixtures now exercise the same shared `GetTypeFromTypeNode` ->
`GetTypeFromTypeReference` path used by `Checker/Symbols`. Additional local
checks cover a missing named reference and its deduplicated `2304` diagnostic,
a non-generic type-parameter reference and its `2315` diagnostic, and an
interface reference resolved through initialized global symbols with cached
type identity.

The Go oracle initializes the real name resolver from the standalone checker
state for bound type-parameter fixtures. Tuple fixtures remain parse-only so
the C# and Go checkers execute the same eager path; the standalone oracle has no
program globals or standard library. No replacement standard-library `Array` or
`ReadonlyArray` type is constructed. Arrays and rest-only tuples therefore fail
explicitly until the real global array targets are initialized by the checker
program slice. Deferred bound-alias metadata, qualified names, type literals,
template literal types, and `keyof` also fail explicitly with
`NotSupportedException`. Nested named references in
composite nodes such as unions now reach the same shared TypeReference path.
Structured
variadic normalization cases owned by `TupleTypes` retain that slice's explicit
failures.

Build and run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet build eng/verify/checktypenodes/CheckTypeNodesVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
pwsh eng/verify/run.ps1 -Name checktypenodes -UpstreamRoot .reference/TypeScript/tsc/internal -Configuration Release
```

Only expression forms used directly as literal-type operands are handled in
the type-node slice. General expression checking, deferred type references,
array target initialization, and the remaining type-node families are deferred
to their owning slices. Name lookup shared with `Checker/Symbols` delegates to
the integrated `Checker/NameResolution` resolver.
