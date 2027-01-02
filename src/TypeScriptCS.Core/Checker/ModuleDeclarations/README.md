# Checker/ModuleDeclarations

Apache-2.0 modifications: this slice ports `checkModuleDeclaration` and its
direct helpers from `microsoft/TypeScript` v7.1.2 commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, using only
`.reference/TypeScript/tsc/internal/checker/checker.go` as the behavioral
source.

`CheckModuleDeclaration` preserves the Go call order: body traversal and unused
identifier registration, global augmentation ambient grammar, module import
attribute checking, module-element context and modifier grammar, declaration
collision checks, merged-declaration export checks, non-ambient instantiated
module checks, and ambient external module or augmentation checks. Symbol,
source-file, and declaration-array identities are preserved. Diagnostics keep
their UTF-8 byte ranges and source order.

`CheckModuleDeclarations(SourceFile)` is the dedicated verifier entry. It
invokes `CheckModuleDeclaration` for each outermost module declaration in source
order. `CheckModuleDeclaration` calls `Checker/SourceChecking`'s real
`CheckSourceElement` path for module bodies and import-attribute type literals.
`SourceChecking` dispatches `ModuleDeclaration` back into this slice,
`ModuleBlock` into the shared `checkBlock` implementation, and `TypeLiteral`
into the landed type-literal checker. Nested and dotted namespace declarations
therefore traverse through the same source-element ordering, current-node
state, JSDoc check, and flow-analysis restoration as top-level declarations.

The slice reuses the landed shared checker behavior directly: module-element
context and declaration-name collisions from `Checker/ModuleChecking`,
modifier and import-attribute grammar from `Checker/Grammar`, merged export
checks and unused-identifier registration from `Checker/InterfaceChecking`,
global `ImportAttributes` lookup and empty-object identity from
`Checker/ExportChecking`, type-literal checking from `Checker/Declarations`, and
type-node resolution from `Checker/TypeNodes`. `GetTypeOfModuleImportAttributes`
uses a reference-identity cache keyed by module symbol, matching the upstream
map.

Module-body statements run through the existing SourceChecking dispatch. A
module declaration nested inside an unported statement container inside a
module body remains an explicit boundary, as do type-literal member kinds
outside the existing `CheckTypeLiteralForVariable` support. Unsupported paths
throw `NotSupportedException` rather than fabricating a successful check.
