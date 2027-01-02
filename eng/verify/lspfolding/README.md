# LSP folding range verifier

This verifier checks the folding-range slice against TypeScript v7.1.2 at
commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

The C# runner drives `DocumentSnapshotStore`, the syntax service parser cache,
UTF-16/UTF-8 converters, node outlining, comment and region spanning, imports,
JSX, templates, line-folding adjustment, collapsed labels, sorting, and
deduplication. It also verifies snapshot immutability, change/save/close/reopen
behavior, cancellation, and non-null empty arrays for documents with no folding
ranges.

The Go oracle is injected into upstream `internal/ls` with `go test -overlay`.
It invokes the real node/region outlining, line-end adjustment, range key,
sorting, and `FoldingRangesOrNull` encoder logic against the same parsed
sources, then compares normalized JSON exactly with the C# snapshot pipeline.

Run it through the repository verifier with `-Name lspfolding`.
