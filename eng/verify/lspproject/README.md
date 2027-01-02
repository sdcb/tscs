<!--
  Derived from microsoft/TypeScript v7.1.2
  (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/lsp/server.go,
  tsc/internal/project/session.go, tsc/internal/ls/diagnostics.go,
  tsc/internal/ls/symbols.go, and tsc/internal/ls/folding.go.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: real-host project corpus lifecycle and strict Go differential verification.
-->

# LSP project corpus verifier

This verifier drives the real public `LspServerHost.RunAsync` entry over an
ordinary `Content-Length` framed JSON-RPC stream. It uses the production
`TypeScriptCS.Core` project reference and does not construct a substitute
server, document store, parser, symbol service, or folding service.

The executable has the unique assembly identity `LSPProjectVerifier`, matching
the `lspproject` directory. Its `verify.json` declares the pinned TypeScript
v7.1.2 upstream inputs at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7` under
`.reference/TypeScript/tsc/internal` and the offline Go 1.27.4 toolchain.

## Lifecycle and stability checks

The verifier negotiates UTF-16 positions, hierarchical document symbols, and
collapsed-text folding labels. For every input file in one server session it
sends:

1. `textDocument/didOpen` with the full disk text and version 1;
2. `textDocument/diagnostic`, `textDocument/documentSymbol`, and
   `textDocument/foldingRange` for the baseline;
3. one incremental `textDocument/didChange` at `(0,0)` inserting
   `const __tscs_lspproject_probe = ;` and a newline, followed by all three pulls;
4. one incremental `textDocument/didChange` deleting that exact line, followed
   by all three pulls;
5. `textDocument/didClose`, followed by all three pulls.

The recovered and closed responses must be byte-for-byte identical to the
baseline for diagnostics, symbols, and folding. The edited response must
contain at least one pull diagnostic. Every source file is re-read and
re-hashed after the run to prove that the host never modified disk bytes.

Only one short-lived host invocation reads an in-memory request stream; no
service remains running after verification.

## Strict Go differential oracle

The embedded Go oracle imports the pinned upstream `internal/project`,
`internal/ls`, `internal/ls/lsconv`, and `internal/lsp/lsproto` packages
directly from the supplied read-only upstream tree. It keeps one real
`project.Session` per root and performs the same open, edit, recover, and
close sequence on the same real files. Its syntactic diagnostic report is
built from upstream `Program.GetSyntacticDiagnostics` and
`lsconv.DiagnosticToLSPPull`; document symbols and folding ranges come from
upstream `LanguageService.ProvideDocumentSymbols` and
`LanguageService.ProvideFoldingRange`.

For each of the 4 phases and 3 features, the raw JSON result emitted by the
real C# host is compared ordinally with the raw JSON produced by the upstream
Go package encoders. No sample is skipped. The Go module is generated in a
uniquely named temporary directory with `GOWORK=off`, `GOPROXY=off`,
`GOSUMDB=off`, and `GOTOOLCHAIN=go1.27.4`, then removed after the run.

## Locked corpora

When both corpus roots are supplied, the verifier validates the pinned
project lock, every source hash, the canonical source tree hash, the
`tsconfig.json` hash, and the exact source file set before starting either
server. The fixed denominators are 125 Vue files and 157 Hono files. Corpus
paths are runtime inputs and are not stored in the repository.

Use the shared runner with both environment variables:

```powershell
$env:TSCS_PROJECT_CORPUS_VUE_ROOT = '<vue-root>'
$env:TSCS_PROJECT_CORPUS_HONO_ROOT = '<hono-root>'

pwsh eng/verify/run.ps1 -Name lspproject `
  -UpstreamRoot .reference/TypeScript/tsc/internal
```

Or pass explicit roots directly to the Release assembly:

```powershell
dotnet build eng/verify/lspproject/LspProjectVerifier.csproj `
  -c Release -m:1 -nr:false
dotnet eng/verify/lspproject/bin/Release/net11.0/LSPProjectVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --repo . `
  --vue-root <vue-root> `
  --hono-root <hono-root> `
  --report <progress-report-path>
```

`TSCS_PROJECT_CORPUS_VUE_ROOT` and `TSCS_PROJECT_CORPUS_HONO_ROOT` are also
accepted as alternatives to the two root options. Supplying only one root is
an error. `--require-corpus` rejects a fixture-only run.

Without corpus roots, the shared runner executes a built-in one-file fixture
through the same real host, Go oracle, lifecycle checks, and report writer.
This keeps `pwsh eng/verify/run.ps1 -Name lspproject` strict without requiring
machine-local corpus paths.

## Strict progress report

`--report <path>` writes one record for every processed file, including all
four phases, all three methods, recovery/close consistency, source SHA256,
corpus lock identities, and exact mismatch evidence. The schema is
`tscs-lsp-project-strict-progress`. Report paths are outputs supplied by the
caller; the verifier itself never writes under the upstream tree or any
corpus root.

Known gaps are distinguished from unexpected mismatches. A run still exits
nonzero when strict parity is incomplete, so a gap cannot be mistaken for a
full pass. Unexpected mismatches, missing responses, host failures, oracle
failures, consistency failures, and disk mutations are counted separately.

## Observed locked-corpus result

The full run over the pinned Vue and Hono trees processes all 282 corpus
files plus the built-in fixture. All 2,264 recovery, close, edited-diagnostic,
and disk-integrity checks pass. Of 3,396 strict Go differentials, 3,384 are
exact and 12 are classified known gaps across three files:

- `vue/packages/runtime-core/src/compat/global.ts`: all four
  `documentSymbols` phases differ because mainline document symbols explicitly
  omit JavaScript assignment-expando declarations (for example
  `SubVue.super = Super`). Classification:
  `unsupported.javascript-assignment-expando-symbols`.
- `vue/packages/shared/src/index.ts` and
  `hono/src/request/constants.ts`: all four `foldingRanges` phases return
  `null` in mainline where Go encodes an empty folding result as `[]`.
  Classification: `wire-gap.empty-folding-range-array`.

There are zero unexpected mismatches. The remaining 279 locked files match Go
across all 12 phase/method differentials: Vue 123/125 and Hono 156/157. The
strict corpus run therefore reports incomplete parity and exits nonzero until
these mainline gaps are fixed or moved into a dedicated strict oracle progress
corpus.
