<!--
  Apache-2.0 modifications of microsoft/TypeScript v7.1.2
  (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
  Documentation for the standalone LSP transport differential verifier.
-->

# LSP transport verifier

This standalone verifier checks the JSON-RPC/LSP stdio transport against
TypeScript v7.1.2 at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

It differentials Content-Length framing, fragmented non-ASCII multi-frame
streams, header errors, request IDs, request/notification/response JSON,
response errors, raw params/result preservation, and `$/cancelRequest` params
against the real Go `internal/jsonrpc` and `internal/lsp/lsproto` packages. Direct
checks cover streaming flush behavior and pending-request cancellation through
`CancellationTokenSource`.

Run it through the shared verifier:

```powershell
pwsh eng/verify/run.ps1 -Name lsptransport -UpstreamRoot .reference/TypeScript/tsc/internal
```

Or run the Release assembly with `--upstream <internal-directory>`. The oracle
uses the offline Go 1.27.4 toolchain and writes only ignored generated files
under `.scratch/`.
