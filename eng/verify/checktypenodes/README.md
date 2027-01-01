# Checker type-node verifier

Source: microsoft/TypeScript v7.1.2, commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`.reference/TypeScript/tsc/internal/checker/checker.go`.
Apache-2.0 modifications: standalone differential verification for TypeScriptCS.

This project references the real `TypeScriptCS.Core` project and uses the exact
`InternalsVisibleTo("CheckTypeNodesVerifier")` grant beside `Checker/TypeNodes`.
It parses real source text through the production `ParseSourceFile` path, then
compares the C# type-node slice against the pinned upstream Go implementation
through a temporary `-overlay` hook. Nothing is written under the upstream tree.

Coverage includes primitive keywords, literal types (strings, templates,
numbers including signed forms, bigints, booleans, and null), unions,
intersections, parenthesized types, readonly operators, nullable and optional
types, and type predicates. Both strict and loose null checking are checked for
type identity, type count, flags, constituent ordering, literal values, and
UTF-8 source spans. Unsupported families such as `TypeReference`, arrays,
tuples, type literals, template literal types, and `keyof` are checked to fail
explicitly with `NotSupportedException`.

Build and run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet build eng/verify/checktypenodes/CheckTypeNodesVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet eng/verify/checktypenodes/bin/Release/net11.0/CheckTypeNodesVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Only expression forms used directly as literal-type operands are handled in
the type-node slice. General expression checking, `TypeReference` resolution,
bound type-alias symbols, and the remaining type-node families are deferred.
