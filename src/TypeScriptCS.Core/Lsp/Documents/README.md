# LSP document overlay slice

This directory ports document overlay and incremental-change handling from
TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`:

- `.reference/TypeScript/tsc/internal/project/overlayfs.go`
- `.reference/TypeScript/tsc/internal/project/filechange.go`
- `.reference/TypeScript/tsc/internal/project/snapshotfs.go`
- `.reference/TypeScript/tsc/internal/project/snapshot.go`
- `.reference/TypeScript/tsc/internal/lsp/lsproto/lsp_generated.go`
- `.reference/TypeScript/tsc/internal/ls/lsconv/converters.go` for language-kind mapping
- `.reference/TypeScript/tsc/internal/core/core.go` for extension fallback

`DocumentOverlayStore` applies batched open, close, change, save, and watched-file
events keyed by protocol `DocumentUri`. Equivalent URI spellings share the same
canonical path key. Incremental changes use the protocol converters from
`Lsp.Protocol`, so UTF-8 and UTF-16 ranges, CRLF line endings, and sequential
edits in one change event all operate on the current document text. Versions
are stored as signed 32-bit values exactly as supplied. Content edits invalidate
`MatchesDiskText`; save and watch events recompute it from the host file; closing
removes the overlay.

`DocumentSnapshotBuilder` and `DocumentSnapshotStore` add copy-on-write host file
caches, forced reloads, cache invalidation, dirty-file filtering, and upstream
open/close-to-change conversion. Finalized snapshots are immutable and numbered
monotonically, so older snapshots retain their versions, overlays, and file
handle identities.

xxh3 parse-cache digests, cached directory enumeration, node_modules realpath
aliases, content-mapper watch filtering, project collections, and a protocol
server are outside this slice.
