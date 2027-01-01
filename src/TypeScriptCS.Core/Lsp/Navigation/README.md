# LSP document symbol navigation slice

This directory ports document-symbol navigation from TypeScript v7.1.2 at
commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`:

- `.reference/TypeScript/tsc/internal/ls/symbols.go`
- `.reference/TypeScript/tsc/internal/lsp/lsproto/lsp_generated.go`
- `.reference/TypeScript/tsc/internal/ls/lsconv/converters.go` for ranges

`DocumentSymbolService` reads source text through an immutable
`DocumentSnapshotStore`, reuses `SyntacticDiagnosticService`'s content-keyed
parser cache, traverses the real parsed AST, and produces hierarchical
`DocumentSymbol` trees with declaration and selection ranges. It supports
namespaces, classes, interfaces, enums, variables/bindings, nested functions,
methods, accessors, properties, signatures, imports, export assignments, and
same-name namespace/property merging. It can also flatten the tree to
`SymbolInformation` when hierarchical symbols are unsupported.

Explicitly unsupported branches are JSDoc `@typedef`/`@callback` document
symbols and JavaScript assignment-expando declaration symbols, including
`JSDeclarationKindProperty`, prototype expandos, `Object.defineProperty`
values, and property kinds inferred for binary/call expressions. Context
cancellation is checked at each child visit. Content-mapper projection
fidelity is consumed through `SpanMap`, but full content-mapper fixtures and a
protocol server are outside this slice.
