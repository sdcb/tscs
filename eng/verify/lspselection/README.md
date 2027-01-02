<!--
  Derived from microsoft/TypeScript v7.1.2
  (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ls/selectionranges.go,
  tsc/internal/astnav/tokens.go, tsc/internal/ls/utilities.go, and
  tsc/internal/lsp/lsproto/lsp_generated.go.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: strict Go differential verification of selection ranges.
-->

# LSP selection range verifier

This verifier checks the converted selection-range core against TypeScript
v7.1.2 at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. The standalone
project has the unique assembly identity `LSPSelectionVerifier`, matches the
`lspselection` directory, references the real `TypeScriptCS.Core` project, and
uses the module-owned `InternalsVisibleTo("LSPSelectionVerifier")` grant.
The same service is now exercised over the real `SessionDispatcher`,
`LspServer`, and CLI stdio by the `lspsession`, `lspserver`, and `lspcli`
verifiers; this project remains the strict core and locked-corpus oracle.

The Go oracle is injected into upstream `internal/ls` with `go test -overlay`.
It calls the real `getSmartSelectionRange`, converter position projection, and
selection-range union semantics over the same parsed sources. Normalized JSON
with the complete parent chain is compared exactly, including null versus an
empty selection array.

Built-in scenarios cover:

- identifiers, call arguments, statements, and full-file roots;
- UTF-16 and UTF-8 positions before and after emoji, accented names, and CJK;
- multi-line function bodies and CR/LF line mapping;
- leading/trailing comments and comment-content ranges;
- quoted strings, template substitutions, and no-substitution templates;
- TSX attributes, expressions, and nested JSX elements;
- mapped-type `readonly`/bracket grouping and colon splitting;
- exact property-name snapping at node end positions;
- nested parentheses through the parsed AST plus direct verification of the
  real `SelectionRangeBuilder` 1000-level ring buffer with 1,200 pushes;
- snapshot open/change/close/reopen immutability and empty inputs.

Locked Vue (125 files) and Hono (157 files) roots are enabled when both
`TSCS_PROJECT_CORPUS_VUE_ROOT`/`TSCS_PROJECT_CORPUS_HONO_ROOT` (or the legacy
`TSCS_PARSE_CORPUS_*` names) are set, or through `--vue-root` and
`--hono-root`. Every file hash, canonical tree hash, `tsconfig.json` hash, and
the exact source set are validated before parsing. Each corpus file receives
deterministic UTF-16 positions distributed across lines, including line-mid
and endpoint probes, and every position is compared strictly with Go.

Run the built-in suite through the shared runner:

```powershell
pwsh eng/verify/run.ps1 -Name lspselection `
  -UpstreamRoot .reference/TypeScript/tsc/internal
```

Run with the locked corpora:

```powershell
$env:TSCS_PROJECT_CORPUS_VUE_ROOT = '<vue-root>'
$env:TSCS_PROJECT_CORPUS_HONO_ROOT = '<hono-root>'

pwsh eng/verify/run.ps1 -Name lspselection `
  -UpstreamRoot .reference/TypeScript/tsc/internal
```

Observed result: 1,717 built-in checks including 1,155 exact Go differential
fields across 11 scenarios; with locked corpora, 47,010 checks including
46,448 exact Go fields across 293 scenarios, with zero mismatches.

The existing C# parser stack bounds a parsed nesting test below the upstream
12,000-parenthesis stress input, so extreme parsed nesting is not repeated in
this verifier; the real selection builder ring buffer is exercised directly
with 1,200 pushes, and real parsed nesting is additionally compared with Go.
