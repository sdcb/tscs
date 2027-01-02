<!--
  Source: microsoft/TypeScript v7.1.2
  (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
  .reference/TypeScript/tsc/internal/compiler/program.go and emitter.go.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: records the observed locked emit-corpus baseline.
-->

# Emit corpus baseline

Measured on 2027-01-02 against:

- Go upstream: microsoft/TypeScript v7.1.2 commit
  `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.
- C# baseline commit: `840e67c16eedcdca759301133115823df0acd553`. Changes
  confined to `eng/oracle/emit-corpus/` after this commit add only the harness
  and reports; they do not change `SourceEmitter` or Core.
- Locked corpus manifests: `vue` with 125 source files and canonical
  `treeSha256=ac5197f7ec0860ef4fd810a1106aea12c2acc1f6d6915a7e6c0bd8eb0977431e`;
  `hono` with 157 source files and canonical
  `treeSha256=377720eb9180b29f062f0c828c5ab118bce4bbb32bace3005b0a2b7c6b8dfc3c`.

## Reproduce

Corpus roots are supplied at runtime; no machine-specific path is stored in
the repository.

```powershell
$env:TSCS_EMIT_CORPUS_VUE_ROOT = '<vue-root>'
$env:TSCS_EMIT_CORPUS_HONO_ROOT = '<hono-root>'

pwsh ./eng/oracle/emit-corpus/run-emit-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc/internal
```

For a clean checkout the wrapper validates both source locks, verifies the
pinned upstream tree, builds the offline Go probe and Release
`EmitCorpusRunner`, then processes all 282 files. The default reports are
written under ignored `eng/oracle/emit-corpus/.scratch/reports/`.

## Observed result

Configuration for both emitters: target `ESNext`, module `ESNext`,
`verbatimModuleSyntax=true`, LF newlines, retained comments, no added BOM, no
type checking, and no module resolution.

| Corpus | Denominator | Passed | unsupported | syntax | emit | bytes mismatch | Coverage |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `vue` | 125 | 92 | 33 | 0 | 0 | 0 | 73.60% |
| `hono` | 157 | 146 | 11 | 0 | 0 | 0 | 92.99% |
| Total | 282 | 238 | 44 | 0 | 0 | 0 | 84.40% |

All 282 manifest files were processed and recorded exactly once. The strict
runner returned exit code `1` because coverage is below 100%.

All 238 passing files matched the real Go single-file `Program.Emit` output
byte for byte, totaling 1,021,217 UTF-8 output bytes. The Go probe completed
without a program/emit error for every request and reported no Go syntax
diagnostics; 281 files produced one JavaScript output, while
`vue/packages/global.d.ts` was filtered by Go as a declaration file.

## First-blocker groups

The 44 blocked files have four normalized first-blocker groups, all explicit
`NotSupportedException` boundaries of the guarded public facade:

| Category | First blocker | Files |
| --- | --- | ---: |
| `unsupported` | enum runtime transform is required by `KindEnumDeclaration` | 29 |
| `unsupported` | namespace runtime transform is required by `KindModuleDeclaration` | 9 |
| `unsupported` | Parameter properties require the runtime-syntax transform | 5 |
| `unsupported` | Only non-declaration `.ts` and `.mts` source files are supported (`global.d.ts`) | 1 |

There are no `syntax`, `emit`, or `bytes_mismatch` blockers in this baseline.
Per-file records and hashes are in `emit-corpus-files.jsonl`; aggregate data is
in `emit-corpus-summary.json` and `emit-corpus-summary.md`.

## Next integration step

Implement the missing transformer stages in descending corpus impact: enum
runtime lowering (29 files), namespace lowering (9), and parameter-property
runtime lowering (5). Declaration files remain an explicit public-facade
boundary and must still be counted in the fixed 282-file denominator.
