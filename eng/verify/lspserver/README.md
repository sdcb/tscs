# LSP server verifier

This verifier checks the stream-based JSON-RPC server slice against the
TypeScript v7.1.2 wire shapes at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

Tests use manual `Content-Length` framing and raw JSON inspection for complete
initialize, document synchronization, pull diagnostics, document symbols,
folding ranges, selection ranges, assignment-expando document symbols, empty
folding arrays, UTF-8/UTF-16 selection positions, pipelined requests,
cancellation, empty documents, deep selection parent-chain serialization,
shutdown, exit, malformed params, unknown methods, and JSON parse errors. A
short-lived child invocation exercises the public
`LspServerHost.RunStdioAsync` entry over real redirected OS standard input and
output streams; the child exits after the exit notification and is not a
long-running service.

Run it through the repository verifier with `-Name lspserver`.
