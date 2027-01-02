<!--
  Derived from microsoft/TypeScript v7.1.2
  (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ls/selectionranges.go,
  tsc/internal/astnav/tokens.go, tsc/internal/ls/utilities.go, and
  tsc/internal/lsp/lsproto/lsp_generated.go.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: C# smart selection-range expansion core and verification surface.
-->

# LSP selection range slice

This directory ports the smart selection-range core from TypeScript v7.1.2 at
commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`:

- `.reference/TypeScript/tsc/internal/ls/selectionranges.go`
- `.reference/TypeScript/tsc/internal/astnav/tokens.go` for
  `GetTouchingPropertyName` and token lookup
- `.reference/TypeScript/tsc/internal/ls/utilities.go` for
  `GetChildrenFromNonJSDocNode`
- `.reference/TypeScript/tsc/internal/lsp/lsproto/lsp_generated.go` for
  `SelectionRange` and the nullable response union

`SelectionRangeService` reads immutable `DocumentSnapshotStore` snapshots,
reuses `SyntacticDiagnosticService`'s parser cache, converts real protocol
positions through `Converters` for UTF-8, UTF-16, or UTF-32, and builds nested
`SelectionRange` parent chains from UTF-8 byte offsets.

The migrated algorithm preserves the upstream traversal and ordering:

- enclosing syntax-list ranges, multi-line function-body ranges, trailing
  single-line comment ranges including the inner content after `//`,
- synthesized `${expression}` template ranges and string/template inner
  content ranges,
- skipped block, template-trivia, single-declarator, and selected JSDoc nodes,
- mapped-type token grouping and colon splitting through real syntax lists,
- property-name snapping at node end positions using the upstream full
  `getTokenAtPosition` binary-search and preceding-token rules,
- range deduplication, innermost-to-outermost parent construction, and the
  1000-range ring-buffer depth cap.

`SelectionRangeService` is wired through `LanguageSession`,
`SessionDispatcher`, and `LspServer` as `textDocument/selectionRange`, including
`selectionRangeProvider: true` capability advertisement, UTF-8/UTF-16 protocol
positions, cancellation checks, and recursive parent serialization.
