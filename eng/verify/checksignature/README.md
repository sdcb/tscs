# CheckSignatureVerifier

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This standalone verifier exercises the independent
`Checker/SignatureChecking` entry points through the real `ProgramGraph` and
Program-bound `Checker`. For every fixture it identifies the same signature or
type-literal nodes as the Go oracle, invokes the migrated checks in source order,
and compares the resulting diagnostic code, category, UTF-8 byte range, key,
text, file, flags, arguments, message chain, and related information with the pinned Go
`checkSignatureDeclaration` and `checkTypeLiteral` implementations. A fixture's
`typeLiteral` mode calls the type-literal entry so property/index constraints,
numeric and string index interactions, recursive type-literal returns, and
duplicate index signatures are compared end to end.

The differential corpus covers function, method, call, construct, index,
function-type, and constructor-type signatures; type-parameter constraints,
defaults, forward references, duplicate and reserved names;
`this` parameter placement and constructor restrictions; rest-parameter type diagnostics;
array-to-`ReadonlyArray` rest assignability;
parameter initializers and parameter properties; no-implicit-any signature
diagnostics; generic type-reference constraints; accessors; and nested
function types; and type-literal index-signature grammar, no-implicit-any,
property/index and index/index assignability, numeric properties, duplicates,
and recursive index return types. C#-only boundary checks assert explicit
`NotSupportedException` failures for binding patterns, untyped parameters,
parameter decorators, JSDoc, async return types, non-void generator return types,
and arrow parameter
resolution through the context-sensitive symbol path.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checksignature -UpstreamRoot ../upstream/tsc/internal
```

The project uses the unique assembly name `CheckSignatureVerifier`, matching the
directory and the `InternalsVisibleTo` grant in `Checker/SignatureChecking`. The
Go oracle is compiled through a temporary overlay and never writes to the
read-only upstream tree.
