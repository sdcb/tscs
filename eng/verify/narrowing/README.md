# Checker narrowing verifier

Source: microsoft/TypeScript v7.1.2, commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`.reference/TypeScript/tsc/internal/checker/flow.go` and `checker/checker.go`.
Apache-2.0 modifications: differential verification for TypeScriptCS.

This project references the real `TypeScriptCS.Core` project and uses the
dedicated `InternalsVisibleTo("NarrowingVerifier")` grant beside
`Checker/Narrowing`. It parses expression fixtures through the production
`Parser.ParseSourceFile` path, populates production `SymbolNodeLinks`, and
compares the C# narrowing slice against the pinned upstream Go implementation
through a temporary `-overlay` hook. Nothing is written under the upstream tree.
The Go oracle initializes the same primitive and expression types in the same
order as `Checker.InitializePrimitiveTypes` and `Checker.InitializeExpressionTypes`,
including `NumberOrBigIntType`, `TypeOfType`, `TemplateLiteralTypes`, and
`TemplateConstraintType`, so 32-bit type identities and allocation counts align.

The strict and loose matrices cover:

- adjusted type facts and nullable filtering for primitives, literals, and
  primitive unions;
- truthiness, falsiness, `!`, parentheses, non-null assertions, logical binary
  conditions, comma expressions, and compound assignments;
- `typeof` guards with either operand order and all upstream witness names,
  including host-object fallback, positive/negative branches, and `undefined`;
- equality and strict equality against null, string, number, bigint, and boolean
  literals, including loose equality coercion and primitive-to-literal mapping;
- assertion narrowing, boolean comparisons, and optional-chain containment;
- reference candidates, symbol-link matching, direct property access, and
  optional-chain reference containment.

Every observation compares type kind, flags, object flags, 32-bit identity,
constituent order, literal value bits/text, fresh-regular links, and final type
allocation counts. A separate negative matrix requires call predicates,
`instanceof`, `in`, discriminant properties, global `Function`/`NonNullable`/
empty-object usage, and strict unknown/any adjustments to fail explicitly.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet build eng/verify/narrowing/NarrowingVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet eng/verify/narrowing/bin/Release/net11.0/NarrowingVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The verifier can also be launched through its manifest:

```powershell
pwsh eng/verify/run.ps1 -Name narrowing -UpstreamRoot .reference/TypeScript/tsc/internal
```
