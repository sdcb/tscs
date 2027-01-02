<!--
  Apache-2.0 modifications of microsoft/TypeScript v7.1.2
  (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
  Documentation for the C# port of the LSP transport.
-->

# LSP transport slice

This directory ports the JSON-RPC and LSP base-protocol transport from
TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`:

- `.reference/TypeScript/tsc/internal/jsonrpc/baseproto.go`
- `.reference/TypeScript/tsc/internal/jsonrpc/jsonrpc.go`
- `.reference/TypeScript/tsc/internal/lsp/lsproto/baseproto.go`
- `.reference/TypeScript/tsc/internal/lsp/lsproto/jsonrpc.go`
- `.reference/TypeScript/tsc/internal/lsp/lsproto/lsp_generated.go` for
  `CancelParams`, `IntegerOrString`, and LSP error codes
- `.reference/TypeScript/tsc/internal/lsp/lsp.go` for deferred raw params
- `.reference/TypeScript/tsc/internal/lsp/server.go` for `$/cancelRequest` and
  pending-request cancellation

`Reader` incrementally parses `Content-Length` headers and reads exact UTF-8
byte payloads from a stream, including payloads split at arbitrary byte
boundaries and multiple consecutive frames. `Writer` emits the upstream header
and flushes each frame. Framing failures keep the upstream error categories and
messages where practical.

`Message`, `RequestMessage`, `ResponseMessage`, `ID`, `ResponseError`, and the
error codes cover request, notification, response, integer and string IDs, and
JSON-RPC/LSP error values. Inbound params, result, error data, and response
payloads stay as validated raw UTF-8 JSON (`JsonValue`), so parsing does not
require reflection or generated type metadata. Serialization follows upstream
field order, omission rules, ID normalization, and minimal Go v2 string
escaping. The implementation is compatible with NativeAOT.

`RequestCancellationRegistry` ports pending request tracking and
`$/cancelRequest` handling. It accepts integer and string IDs, cancels the
matching `CancellationToken`, ignores malformed cancellation params, and maps
cancelled operations to LSP error code `-32800` (`RequestCancelled`).

Connection loops, the LSP method registry, typed method params/results, and the
language server itself are outside this transport slice.
