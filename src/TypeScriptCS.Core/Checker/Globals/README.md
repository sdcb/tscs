# Checker/Globals

Apache-2.0 modifications: this directory ports global type and symbol resolution
from the pinned Microsoft TypeScript v7.1.2 Go compiler at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. The source reference is
`.reference/TypeScript/tsc/internal/checker/checker.go`.

`Checker.Globals.cs` implements the common resolver pipeline used by checker
stages:

- memoized type, type-alias, value-symbol, type-symbol, and type-list resolvers;
- `getGlobalType` class/interface filtering, declared type-parameter arity checks,
  declaration lookup, and `emptyObjectType`/`emptyGenericType` fallbacks;
- `getGlobalSymbol` lookup through the canonical name resolver and checker-global
  missing-symbol diagnostics;
- type-alias parameter queries and memoized alias arity diagnostics;
- generic global type references and strict callable/newable function fallback;
- `InitializeGlobalTypes`, which resolves `IArguments`, `Array`, `Object`,
  `Function`, `CallableFunction`, `NewableFunction`, `String`, `Number`,
  `Boolean`, `RegExp`, `ReadonlyArray`, `ThisType`, `Symbol`, `BigInt`, and
  `Iterable`, creates the `Array<any>`, `Array<auto>`, and
  `ReadonlyArray<any>` references, and keeps the automatic-array marker unique.

The implementation consumes the existing `Program.Globals` symbol table,
`GetDeclaredTypeOfSymbol`, name-resolution, object-type member, and type factory
implementations. It does not synthesize core library interfaces or duplicate
the existing `CreateArrayType`, `InitializeObjectLiteralTypes`, or symbol
declaration-resolution methods.

When an interface symbol has multiple merged declarations, the existing
declaration-type slice can collect one local type parameter per declaration
using the raw parameter symbols. `GetGlobalType` reconciles those parameters by
their canonical `GetMergedSymbol` identity and updates the interface's resolved
type-argument list and instantiation cache. Upstream's
`getSymbolOfDeclaration` already performs this merge before type-parameter
collection; the reconciliation is a no-op once the declaration-type slice does
so as well. This keeps `Array<T>` at arity one after loading the full `lib.d.ts`
dependency graph.

Missing `reportErrors` global lookups emit the checker-global
`Cannot find global type/value` diagnostic. The shared name resolver currently
reports failed lookups only at source nodes, so `GetGlobalSymbol` supplies the
null-location fallback after resolution fails. Suggestion-lib and typo-suggestion
diagnostic selection remain with the shared name-resolution slice.

The Program context owns the call site in `NewChecker`. Within this slice's
write boundary, verification creates a real `Checker.Program`, loads the
bundled `lib.d.ts` dependency graph, acquires its cached checker, and invokes
`InitializeGlobalTypes` before querying global symbols and types. The method is
idempotent so a later Program integration can add the same initialization call
without changing type identity.

Run the multi-file Go differential verifier with:

    pwsh eng/verify/run.ps1 -Name checkglobals

Pass `-UpstreamRoot <tsc-or-internal>` when the pinned Go checkout is not at
the repository's default `.reference/TypeScript` location.

The verifier uses its own `CheckGlobalsVerifier` assembly and exercises real
library loading, merged globals, core type identities, object member access,
alias and symbol resolvers, arity/kind errors, and missing-global diagnostics.
The full-library fixture disables `strictBindCallApply` because resolving the
bundled `CallableFunction extends Function` hits the existing `Checker/Symbols`
unsupported heritage-analysis boundary; a strict custom-library fixture covers
the strict resolver path without heritage clauses. Member enumeration for
`Function`, `Array`, `String`, and `Number` is likewise skipped in the full
library fixture because `lib.dom.d.ts` pulls ES2015 computed-key augmentations
that the existing `Checker/ObjectTypes` slice rejects. Object members and
merged project interfaces remain verified through the real object-type slice.
