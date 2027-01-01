# LSP syntax diagnostic verifier

This verifier checks the TypeScriptCS path from immutable document snapshots
through the real parser to protocol diagnostics against TypeScript v7.1.2 at
commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

It covers UTF-16 and UTF-8 ranges, cross-line incremental edits, full document
replacement, JSON syntax diagnostics, URI-equivalent requests, consecutive
versions of the same file, save cache reuse, close-to-disk recovery, parser
diagnostic ordering and deduplication, and real `lsconv.DiagnosticToLSPPull`
conversion. It does not start a server or produce semantic diagnostics.

The Go oracle compiles an in-package test via `go test -overlay` against
`.reference/TypeScript/tsc/internal/project` and runs offline with Go 1.27.4.

```powershell
pwsh eng/verify/run.ps1 -Name lspsyntax -UpstreamRoot .reference/TypeScript/tsc/internal
```

Or run the Release assembly directly with `--upstream <internal-directory>`.
