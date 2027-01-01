# LSP document overlay verifier

This standalone verifier checks the TypeScriptCS document overlay slice against
the real upstream Go implementation at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

It covers upstream `processChanges` lifecycle behavior, UTF-8 and UTF-16
incremental ranges, CRLF updates, ordered multi-change application, whole
document replacement, signed 32-bit versions, disk-match invalidation, close and
reopen behavior, content-change panics, language-kind fallback, `DocumentUri`
normalization and round-tripping, file snapshot caching/reload/invalidation,
open/close conversion, immutable snapshot history, and handle identity reuse.

The Go oracle uses `go test -overlay` to compile an in-package test against
`.reference/TypeScript/tsc/internal/project` without modifying the upstream
tree. The oracle also checks real `lsproto` and `lsconv` URI conversions. It
runs offline with Go 1.27.4.

```powershell
pwsh eng/verify/run.ps1 -Name lspdocuments -UpstreamRoot .reference/TypeScript/tsc/internal
```

Or run the Release assembly directly with `--upstream <internal-directory>`.
