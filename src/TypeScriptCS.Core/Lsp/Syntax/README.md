# LSP syntax diagnostics slice

This directory connects versioned LSP document snapshots to the real parser and
syntactic diagnostic conversion from TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`:

- `.reference/TypeScript/tsc/internal/project/parsecache.go`
- `.reference/TypeScript/tsc/internal/project/compilerhost.go`
- `.reference/TypeScript/tsc/internal/compiler/program.go` for syntactic collection,
  sorting, and deduplication
- `.reference/TypeScript/tsc/internal/ls/diagnostics.go`
- `.reference/TypeScript/tsc/internal/ls/lsconv/converters.go`
- `.reference/TypeScript/tsc/internal/diagnosticwriter/diagnosticwriter.go`

`SyntacticDiagnosticService` reads the current `FileHandle` from
`DocumentSnapshotStore`, parses its content with the mainline parser, combines
parser and JavaScript syntax diagnostics, sorts and deduplicates them using the
shared AST comparison rules, and converts ranges to UTF-8 or UTF-16 LSP
positions through `Lsp.Protocol.Converters`. The parse cache is keyed by file,
path key, script kind, and complete content, so consecutive document versions
never reuse stale syntax trees while identical saves can reuse a parse.

Semantic/checker diagnostics, content-mapper diagnostics, option-dependent JS
beyond parser diagnostics, complete language tables, and a protocol server are
outside this slice.
