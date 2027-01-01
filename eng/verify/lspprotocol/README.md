# LSP protocol verifier

This standalone console verifier checks the TypeScriptCS LSP protocol
conversion slice against the real upstream Go implementation at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

It covers protocol ordering, LF/CR/CRLF line starts, UTF-8 and UTF-16
coordinates, clamping, non-ASCII and supplementary characters, span-map
projections, supplemental source files, and `TextChange`/`TextEdit` conversion.
The Go oracle imports `.reference/TypeScript/tsc/internal/ls/lsconv` and
`.reference/TypeScript/tsc/internal/lsp/lsproto` from the supplied upstream
tree and runs offline with Go 1.27.4.

Run it through the shared verifier:

```powershell
pwsh eng/verify/run.ps1 -Name lspprotocol -UpstreamRoot .reference/TypeScript/tsc/internal
```

Or run the Release assembly directly with `--upstream <internal-directory>`.
