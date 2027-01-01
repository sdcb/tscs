# Checker/AliasResolution

Apache-2.0 modifications: this slice ports the cross-module alias resolution
core of `microsoft/TypeScript` v7.1.2 commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7` from
`.reference/TypeScript/tsc/internal/checker/checker.go` and `links.go`.

The checker consumes the real `ProgramGraph` through `AttachProgramGraph`. Each
import edge is indexed by its containing source file and the literal's exact
UTF-8 range, so a repeated specifier with another resolution mode keeps its own
target. Resolved edges use the loader's canonical module node and target
`SourceFile`; declarations and exports remain Binder-created symbols and symbol
tables with their original reference identity.

Supported target paths include renamed named imports, default imports, namespace
imports for ordinary TypeScript ES modules, named local exports, named
re-exports, chained re-exports, `export * as`, recursive `export *` tables,
type-only marker propagation, and cycle detection. A namespace import whose
module has a default export creates the upstream metadata clone of the module
symbol; module type materialization remains with the type-checker slices. Alias
links cache immediate targets, transitive targets, and type-only declarations.
Structured failures are exposed through `AliasResolutionFailureSink` for the
checker diagnostics owner.

This slice intentionally stops at explicit boundaries. It does not implement
ambient module lookup, CommonJS `require` or `export =` member typing, Node20+
`module.exports` interop, Node16/NodeNext ESM-to-CommonJS synthetic-default
format selection, declaration/JavaScript namespace-import synthetic default
wrappers, declaration merging, late-bound export tables, or diagnostic text and
related-info attachment. Alias cycles use a dedicated `AliasTarget`
resolution stack because the current Checker/Symbols resolution stack recognizes
only its `Type` property; the stacks must become one when that owner adds
`AliasTarget`. General lexical `ResolveName` belongs to Checker/NameResolution;
local export-specifier lookup here covers the top-level source-file path needed
by alias targets.
