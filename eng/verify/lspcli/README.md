# LSP CLI verification

`LspCliVerifier` is the independent process-level acceptance project for
`tscs --lsp`. It references the CLI only as a build dependency
(`ReferenceOutputAssembly="false"`) and drives real child processes over
Content-Length framed stdio JSON-RPC.

Source basis: microsoft/TypeScript v7.1.2, commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`.reference/TypeScript/tsc/cmd/tsc/main.go`,
`.reference/TypeScript/tsc/cmd/tsc/lsp.go`, and
`.reference/TypeScript/tsc/internal/lsp/server.go`.
Apache-2.0 modifications: original CLI verifier over the public
`LspServerHost` entry.

The verifier starts fresh `tscs --lsp` processes for every scenario, closes
stdin after each scenario, enforces per-frame and process-exit timeouts, and
kills any hung process tree in `finally` so no test server remains resident.

Covered behavior includes:

- exact `--version`, updated `--help`, and fail-closed malformed `--lsp`
  invocations;
- fragmented initialization frames and multiple coalesced frames on stdin;
- initialize capability negotiation, string request IDs, initialized
  notification, didOpen/didChange/didSave/didClose, and document symbol,
  folding range, selection range, and syntax pull diagnostics;
- pipelined concurrent feature requests and `$/cancelRequest` while a large
  document-symbol request is in flight, returning JSON-RPC `-32800` and
  continuing to shutdown;
- real-process assignment-expando document-symbol merging and the exact empty
  `[]` folding-range wire response;
- real-process `textDocument/selectionRange` over UTF-16 and UTF-8 sessions,
  pipelined requests, empty documents/positions, cancellation `-32800`, and
  recursive parent chains with omitted leaf parents;
- normal `shutdown` + `exit`, `exit` without prior shutdown, stdin EOF without
  shutdown, and malformed framing failure with stderr/exit-code checks;
- verification that stdout contains only framed JSON-RPC responses and no
  trailing process output.

Run from the repository root:

```powershell
dotnet build eng/verify/lspcli/LspCliVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/lspcli/bin/Release/net11.0/LspCliVerifier.dll
```

Run through the shared offline verifier harness:

```powershell
pwsh eng/verify/run.ps1 -Name lspcli
pwsh eng/verify/run.ps1 -Name lspcli -Aot
```

Pass `--cli <path>` to test a NativeAOT `tscs` executable. The verifier is
NativeAOT-compatible and does not require Go or the upstream checkout.
