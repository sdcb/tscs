# LSP session verifier

This verifier checks the typed language-session lifecycle and dispatch slice
against TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

The C# runner checks initialization negotiation, lifecycle error codes,
didOpen/didChange/didSave/didClose snapshot transitions, pull diagnostics,
document symbols, folding ranges, selection ranges, shutdown, exit, and
cancellation. It drives the real `DocumentSnapshotStore`, syntax, navigation,
folding, and selection-range services.

The Go oracle is injected into upstream `internal/lsp` with `go test -overlay`.
It calls the real `Server.handleInitialize`, document notification handlers,
diagnostic/symbol/folding/selection-range handlers, and
`project.Session`/`LanguageService`, then compares normalized initialize
results and per-step outputs exactly with the C# typed dispatcher.

Run it through the repository verifier with `-Name lspsession`.
