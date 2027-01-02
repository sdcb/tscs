# Checker/AliasResolution

Apache-2.0 modifications: this slice ports the cross-module alias resolution
core of `microsoft/TypeScript` v7.1.2 commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7` from
`.reference/TypeScript/tsc/internal/checker/checker.go` and `links.go`.

The checker consumes the real `ProgramGraph` through `AttachProgramGraph`. Before
falling back to an import edge, it resolves exact ambient modules from the shared
checker globals, then pattern ambient modules using the upstream best-pattern
search and augmentation tables. Each import edge is indexed by its containing
source file and the literal's exact UTF-8 range, so a repeated specifier with
another resolution mode keeps its own target. Resolved edges use the loader's
canonical module node and target `SourceFile`; declarations, raw exports,
`export =` namespace tables, and merged symbols remain Binder/Program-created
symbols and tables with their original reference identity. Failed module names
reach `AliasResolutionFailureSink`, allowing the module-checking owner to select
the upstream node-core-module diagnostic from the same name set as
`core.NodeCoreModules`.

Supported target paths include renamed named imports, default imports, namespace
imports for TypeScript and ambient modules, named local exports, external and
internal import-equals, named re-exports, chained re-exports, `export * as`,
recursive `export *` tables, CommonJS `export =` export tables and static
namespace members, type-only marker propagation, and cycle detection. Entity
names use the shared `ResolveName` scope pipeline. A namespace import whose
module has a default export, or whose `export =` target supplies call/construct
signatures or a default property, creates the upstream metadata clone of the
module symbol; module type materialization remains with the type-checker slices.
Export assignment targets follow upstream `getTargetOfAliasLikeExpression`:
class expressions take the symbol of `CheckExpressionCached`, and entity names
without an immediate alias target are checked through `CheckExpressionCached`
and resolved with `GetResolvedSymbolOrNil`, preserving diagnostics, type links,
and the shared unknown symbol. Export assignments contained by a namespace bail
out before expression checking, matching upstream `getTargetOfExportAssignment`.
Alias links cache immediate targets, transitive targets, and type-only
declarations. Structured failures are exposed through
`AliasResolutionFailureSink` for the checker diagnostics owner.

This slice intentionally stops at explicit boundaries. It does not implement
CommonJS `require` variable aliases, arbitrary type-checker member extraction
from `export =` values, Node20+ `module.exports` interop, Node16/NodeNext
ESM-to-CommonJS synthetic-default format selection, JavaScript and complex
dependent-type namespace wrappers, late-bound export tables, or complete
diagnostic text, module-not-found chains, `@types/` guidance, and related-info
attachment. Alias cycles share the checker type-resolution stack through
`TypeSystemPropertyName.AliasTarget`.
