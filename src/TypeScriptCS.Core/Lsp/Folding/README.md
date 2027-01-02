# LSP folding range slice

This directory ports folding ranges from TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`:

- `.reference/TypeScript/tsc/internal/ls/folding.go`
- `.reference/TypeScript/tsc/internal/ls/utilities.go`
- `.reference/TypeScript/tsc/internal/astnav/tokens.go`
- `.reference/TypeScript/tsc/internal/lsp/lsproto/lsp_generated.go`

`FoldingRangeService` reads source text through `DocumentSnapshotStore`, reuses
the syntax slice's content-keyed parser cache, and translates node, leading
comment, JSX, template, import, call, and region outlining. It supports both
character folding and `lineFoldingOnly` end-line adjustment, optional collapsed
text capability, stable ordering, exact-key deduplication, UTF-8/UTF-16 range
conversion, and cancellation checks at the same traversal points as Go. Empty
results retain a non-null empty array, matching the upstream LSP encoder's
`[]` wire response.

Content-mapped projections are traversed through `SupplementalSourceFiles` and
`SpanMap`, but this slice's differential fixture set covers ordinary document
snapshots. Protocol request dispatch and server registration are outside this
slice.
