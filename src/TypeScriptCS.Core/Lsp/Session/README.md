# LSP session and typed dispatch slice

This directory ports the minimal language-session lifecycle and business
dispatch from TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`:

- `.reference/TypeScript/tsc/internal/lsp/server.go`
- `.reference/TypeScript/tsc/internal/project/session.go`
- `.reference/TypeScript/tsc/internal/ls/diagnostics.go`
- `.reference/TypeScript/tsc/internal/ls/symbols.go`
- `.reference/TypeScript/tsc/internal/ls/folding.go`
- `.reference/TypeScript/tsc/internal/ls/selectionranges.go`

`SessionDispatcher` owns the typed lifecycle (`NotInitialized`, `Initializing`,
`Running`, `ShutdownRequested`, `Exited`), negotiates UTF-8 or UTF-16 using the
upstream rule, and dispatches initialize, initialized, didOpen/didChange/
didSave/didClose, pull diagnostics, documentSymbol, foldingRange, shutdown, and
selectionRange, shutdown, and exit. After shutdown, further business requests return `InvalidRequest`;
exit marks the dispatcher exited and returns an `ExitResult` for the transport.
`LanguageSession` reuses `DocumentSnapshotStore` plus the migrated syntax,
navigation, folding, and selection-range services.

This slice is transport-neutral: JSON-RPC framing, method-string mapping,
server-to-client requests, dynamic registration, and process exit belong to the
separate transport slice. Workspace folders, project/tsconfig graphs, lib-file
resolution, semantic/suggestion/declaration diagnostics, file watching, and
content-mapper processes are not available here. Pull diagnostics therefore
returns the migrated syntactic diagnostics subset while retaining the upstream
initialize capability fields for differential comparison.
