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
- C# mainline baseline: `0b626435a6eb102ba2cb06d93a0a873ad8dd4292`
  (`main` at baseline time, containing runtime emit commit
  `661f85640ca2eae4bff39877354b76f039d81a51` that wires the runtime stage into
  the ESNext emitter). This branch additionally updates the public
  `SourceEmitter` declaration-filter outcome contract and the two
  verifier/comparator suites; Core runtime lowering comes from that mainline
  baseline.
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
| `vue` | 125 | 125 | 0 | 0 | 0 | 0 | 100.00% |
| `hono` | 157 | 157 | 0 | 0 | 0 | 0 | 100.00% |
| Total | 282 | 282 | 0 | 0 | 0 | 0 | 100.00% |

All 282 manifest files were processed and recorded exactly once. The strict
runner returned exit code `0` because coverage is 100%.

Both sides produced 281 output files and matched every output path and all
1,504,635 UTF-8 output bytes. `vue/packages/global.d.ts` is the remaining
manifest file: both sides produced zero output files and recorded success with
no emit diagnostics (`SourceEmitOutcome.NoOutput` locally, `EmitSkipped=false`
with empty `Files`/`EmittedFiles` in Go). The comparator verifies file counts
and paths separately from bytes, so zero files cannot equal one empty file.
The Go probe completed without a program/emit error for every request and
reported no Go syntax diagnostics.

## First-blocker groups

There are no `unsupported`, `syntax`, `emit`, or `bytes_mismatch` blockers in
this baseline. The normalized first-blocker group count is zero.
Per-file records and hashes are in `emit-corpus-files.jsonl`; aggregate data is
in `emit-corpus-summary.json` and `emit-corpus-summary.md`.

The companion `PublicEmitVerifier` covers the dedicated output states against
real Go `Program.Emit`: valid `.d.ts` and `.d.mts` filtered to zero files, an
ordinary empty `.ts` input emitting one file, and an invalid declaration
returning parse diagnostics with no output. It passes 20 result differentials
(18 emitted files and 2 filtered no-output), 3 `NoEmitOnError` parse-error
boundaries, 19 explicit unsupported-path checks, and 13 API contract checks.

## Next step

Keep the fixed 282-file denominator and strict exit code as future runtime,
module, or public-facade slices land. Any regression in output count, path, or
bytes will remain a nonzero failure.
