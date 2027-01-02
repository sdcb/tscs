<!--
  Source: microsoft/TypeScript v7.1.2
  (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
  .reference/TypeScript/tsc/internal/compiler/program.go and emitter.go.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: documents the locked emit-corpus differential harness.
-->

# Locked emit-corpus differential

This directory compares the public `SourceEmitter.EmitSourceFile` facade with a
real single-file Go `Program.Emit` over the locked 282-file Vue and Hono source
corpus. It reads the corpus trees as immutable inputs and never modifies source
files, packages, or project configuration.

## Locked denominator

The runner consumes the existing portable manifests in
`../parse-corpus/locked-corpus/`:

- `vue.sha256`: 125 TypeScript source files, canonical tree
  `ac5197f7ec0860ef4fd810a1106aea12c2acc1f6d6915a7e6c0bd8eb0977431e`.
- `hono.sha256`: 157 TypeScript source files, canonical tree
  `377720eb9180b29f062f0c828c5ab118bce4bbb32bace3005b0a2b7c6b8dfc3c`.

Both manifests require exactly 282 inputs. The wrapper first invokes the
existing standalone lock verifier, and `EmitCorpusRunner` independently checks
entry counts, relative paths, canonical tree digests, missing/extra files, and
every per-file SHA256 digest before emitting. There is no file cap, filter,
skip list, or early successful exit. Every locked file receives exactly one
report record.

## Comparison configuration

Both implementations receive the same logical rooted path and exact source
text for one file at a time:

- target `ESNext`;
- module kind `ESNext`;
- `verbatimModuleSyntax: true`;
- LF newlines, retained comments, and no added BOM;
- no type checking and no module resolution.

`EmitCorpusRunner` calls the public `SourceEmitter.EmitSourceFile` API through
a Release `ProjectReference` to the real Core project. The Go probe calls
upstream `compiler.NewProgram` and `Program.Emit` with a single file, `NoLib`,
`SingleThreaded`, and `SkipModuleResolution`; it captures the exact emitted
UTF-8 bytes through the emit callback. Local results map explicitly to output
lists: `SourceEmitOutcome.Emitted` supplies one file with its rooted
`OutputFileName` and UTF-8 bytes, `SourceEmitOutcome.NoOutput` supplies zero
files after production eligibility filtering, and `Failed` supplies no output.
The comparator requires equal output counts, equal paths in occurrence order,
and byte-for-byte equal content. A zero-file result is never treated as a
one-file result containing an empty string.

## Components

- `go-probe/main.go`: persistent offline Go oracle speaking one JSON request
  and one JSON response per line, including base64 output bytes and emit or
  syntax diagnostics.
- `EmitCorpusRunner/`: unique `EmitCorpusRunner` assembly that validates the
  lock, invokes the public emitter on every file, drives the Go probe, compares
  bytes, classifies each file's first blocker, and writes reports.
- `run-emit-corpus.ps1`: reproducible Release builder and strict runner using
  explicit upstream resolution and offline Go module settings.
- `BASELINE.md`: recorded baseline counts and first-blocker groups.

## First-blocker classes

Every file is assigned one category in this precedence order:

- `unsupported`: `SourceEmitter` throws `NotSupportedException`, including the
  guarded subset's file-name, parser, or transformer boundaries.
- `syntax`: source decoding fails or `SourceEmitter` returns a failed result
  with non-emit diagnostics; the report keeps the first diagnostic code,
  message, and UTF-8 half-open range.
- `emit`: a non-unsupported local exception occurs, a local emit diagnostic is
  returned, Go `Program.Emit` fails, skips, or reports emit diagnostics, or the
  two sides disagree on output count, output path, or Go callback/result
  metadata.
- `bytes_mismatch`: both sides produced the same number of outputs with
  matching paths, but at least one UTF-8 byte array differs; the report records
  the path, first differing byte offset, and both lengths.
- `pass`: both sides produced identical output file lists: the same count, the
  same paths in order, and identical bytes. This includes two zero-file results
  and, separately, one-file results whose bytes have length zero.

The JSON Lines record retains local/Go outcome metadata and the first blocker
for each file. The aggregate JSON and Markdown reports group blockers by
category and normalized first-blocker detail.

## Build and run

Pass corpus roots explicitly or set `TSCS_EMIT_CORPUS_VUE_ROOT` and
`TSCS_EMIT_CORPUS_HONO_ROOT` (the existing parse/project corpus environment
names are also accepted as fallbacks). No machine-specific path is stored in
the repository:

```powershell
pwsh ./eng/oracle/emit-corpus/run-emit-corpus.ps1 `
  -VueRoot '<vue-root>' `
  -HonoRoot '<hono-root>' `
  -Upstream .reference/TypeScript/tsc/internal
```

The default reports are written under ignored `.scratch/reports/`:

- `emit-corpus-files.jsonl`: 282 per-file first-blocker records with logical
  paths, explicit local outcomes, output lists with names/hashes/byte lengths,
  diagnostics, and Go metadata.
- `emit-corpus-summary.json`: machine-readable aggregate counts and all blocker
  groups.
- `emit-corpus-summary.md`: coverage table and top first-blocker groups.

Exit codes are strict: `0` only when all 282 locked files pass, `1` when the
complete denominator was processed but any file was blocked or mismatched, and
`2` for configuration, lock, build, protocol, or I/O failures.
