# LSP navigation verifier

This verifier checks the document-symbol slice against TypeScript v7.1.2 at
commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

The C# runner drives `DocumentSnapshotStore`, the syntax service parser cache,
UTF-16/UTF-8 converters, hierarchical symbols, and flat `SymbolInformation`
output. It exercises namespace merging, nested declarations, Unicode ranges,
CRLF/CR/LF line endings, snapshot immutability, save/close/reopen behavior, and
empty results. Assignment-expando regressions cover binary property and
element assignments, implicit prototype-target tracking, class targets, and
JavaScript `Object.defineProperty` values in both hierarchical and flat forms.

The Go oracle is injected into upstream `internal/ls` with `go test -overlay`.
It invokes the real `getDocumentSymbolsForChildren`, `flattenDocumentSymbols`,
and parser/converters code, then compares normalized JSON exactly with the C#
snapshot pipeline.

Run it through the repository verifier with `-Name lspnavigation`.
