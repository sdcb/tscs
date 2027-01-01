# LSP protocol conversion slice

This directory ports the basic LSP position types and coordinate conversion
logic from TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`:

- `.reference/TypeScript/tsc/internal/lsp/lsproto/lsp_generated.go`
- `.reference/TypeScript/tsc/internal/lsp/lsproto/util.go`
- `.reference/TypeScript/tsc/internal/lsp/lsproto/lsp.go`
- `.reference/TypeScript/tsc/internal/ls/lsconv/linemap.go`
- `.reference/TypeScript/tsc/internal/ls/lsconv/converters.go`
- `.reference/TypeScript/tsc/internal/ls/format.go` for text-edit conversion
- `.reference/TypeScript/tsc/internal/fourslash/fourslash.go` for reverse edit conversion

The slice covers `Position`, `Range`, `Location`, `TextEdit`,
`PositionEncodingKind`, `DocumentUri`, `URI`, URI JSON-string normalization,
file and dynamic URI conversion, LSP line starts for LF, CR, and CRLF, UTF-8 and
UTF-16 coordinates, diagnostic protocol values and reports, span-map
projections, supplemental source files, and `TextChange`/`TextEdit` conversion.
It reuses `TypeScriptCS.Ast.PositionMap` for UTF-8 to UTF-16 character offsets.

Full protocol message JSON encoding, semantic diagnostic generation, complete
language-kind tables, and raw invalid UTF-8 byte strings are outside this slice.
