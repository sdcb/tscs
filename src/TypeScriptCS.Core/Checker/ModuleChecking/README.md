# Checker/ModuleChecking

Apache-2.0 modifications: this slice ports the import-declaration checking
part of `microsoft/TypeScript` v7.1.2 commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7` from
`.reference/TypeScript/tsc/internal/checker/checker.go` and
`.reference/TypeScript/tsc/internal/checker/grammarchecks.go`.

`CheckImportDeclarations` walks a bound `SourceFile` in child order and invokes
`CheckImportDeclaration` for every `ImportDeclaration` or
`JSImportDeclaration`. `CheckImportDeclaration` follows the Go call order:
module-element grammar, modifiers, external import grammar, import-clause
grammar, binding checks, named-import module resolution, CommonJS helper
requests, side-effect import resolution, JSON-import checks, and import
attributes. The Go helpers `checkGrammarImportClause` and `checkImportBinding`
cover the import-clause and import-specifier paths; the flat namespace-import
name is checked by the same binding routine.

The slice consumes the real `Checker.Program` and its bound `ProgramGraph`.
`Checker.NewChecker` attaches the graph, merges global symbols and module
augmentations through `Checker.GlobalMerge`, and initializes the shared name
resolution and alias resolution stores. Import bindings resolve aliases through
`Checker.AliasResolution`, keeping destination symbol identity. Missing modules
and missing exports are translated from `AliasResolutionFailure` records into
the shared Checker diagnostics, including non-exported local and typo-suggestion
diagnostics where the loaded module exposes the required symbols.

Shared `Checker/Grammar` helpers are reused directly for
`GrammarErrorOnFirstToken`, `GrammarErrorOnNode`, `CheckGrammarModifiers`,
`CheckGrammarImportAttributeValues`,
`CheckGrammarTypeOnlyNamedImportsOrExports`, and
`GetEmitModuleFormatOfFile`. ModuleChecking owns only the import-specific
orchestration and does not redefine those grammar or program-format helpers.

Explicit boundaries remain where the current Core slices do not yet provide
the dependency: imported emit-helper validation when `importHelpers` is enabled,
type checking against a global `ImportAttributes` type, project-reference output
redirects for ambient const enums, JSDoc deprecation suggestions, and on-demand
module resolution for an import nested outside the ProgramGraph top-level import
edges.
Each boundary throws `NotSupportedException` instead of fabricating a declaration
or result. ProgramGraph also currently rejects import-attribute resolution-mode
overrides before source loading, so configured import-attribute fixtures stop at
that existing graph boundary.
`Checker/SourceChecking` will dispatch to `CheckImportDeclaration` in the next
integration round; import declarations inside source-check traversal remain
outside this slice.
