# LSP server stream loop slice

This directory connects the migrated transport and typed session dispatcher to
the upstream JSON-RPC server behavior from TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`:

- `.reference/TypeScript/tsc/internal/lsp/server.go`
- `.reference/TypeScript/tsc/internal/lsp/lsproto/jsonrpc.go`
- `.reference/TypeScript/tsc/internal/lsp/lsproto/lsp.go`

`LspServer` reads Content-Length framed JSON-RPC messages through `Lsp.Transport`
and runs a single ordered dispatch loop with asynchronous feature execution.
Document notifications and requests preserve input order behind a session gate;
`$/cancelRequest` notifications are handled directly by the read loop while a
feature request is pending. The server maps initialize, initialized, didOpen,
didChange, didSave, didClose, pull diagnostics, documentSymbol, foldingRange,
selectionRange, shutdown, exit, cancellation, unknown methods, malformed params, and read
protocol errors using upstream error codes and lifecycle ordering.
`didChange` accepts both range-based incremental edits and full-text
replacements; edits in one notification apply sequentially to the current
overlay using the negotiated UTF-16 or UTF-8 position encoding.

Params decoding and result serialization are manual `System.Text.Json` and
`ArrayBufferWriter<byte>` code with no reflection or runtime JSON metadata;
string escaping and result field order follow the transport's Go-compatible
wire encoding. `LspServerHost.RunAsync` and `RunStdioAsync` provide CLI entry
points over caller streams and standard input/output. The server advertises
`selectionRangeProvider: true` with the other implemented providers, and pull diagnostics remain the
existing syntactic diagnostics subset. Initialize params beyond the client
capabilities consumed by this slice (for example process ID, root URI, locale,
workspace folders, and tracing options) are accepted and ignored; workspace or
project configuration is outside the current dependency set.
