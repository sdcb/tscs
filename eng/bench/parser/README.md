# Parser microbenchmark for the locked 282-input corpus

This directory measures the real Go TypeScript v7.1.2 parser and the real C#
`TypeScriptCS.Parser.Parser.ParseSourceFile` entry on the same locked inputs.
The upstream reference is `microsoft/TypeScript` tag `v7.1.2`, commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, rooted at
`.reference/TypeScript/tsc/internal` by default. The upstream tree is read-only.

The Go and C# benchmark programs use the existing, unmodified manifests under
`eng/oracle/parse-corpus/locked-corpus/`:

- `vue.sha256`: 125 inputs.
- `hono.sha256`: 157 inputs.
- Total denominator: 282 inputs.

Only those 282 manifest paths are loaded, even when the configured corpus root
contains additional source files. Every listed file is checked against its
lowercase SHA-256 digest before verification or measurement begins.

## Workflow

`run-parser-benchmark.ps1` runs these phases in order:

1. Verify the locked upstream checkout with `eng/oracle/scripts/verify-upstream.ps1`.
2. Build the Go probe against the explicit read-only upstream module and build
   the C# probe in Release against the real `src/TypeScriptCS.Core` project.
3. Run the Go parser and the C# parser independently over all 282 locked inputs
   and write canonical node and diagnostic records.
4. Compare both real trees and diagnostic lists field by field. Write only exact
   matches to `eligible.jsonl` and write the full coverage summary to
   `coverage.json`.
5. Start separate Go and C# measurement processes, preload and re-hash the
   eligible sources in memory, then run warmup and measured batches.

The comparison covers `scriptKind`, every node's `depth`, `childIndex`, `kind`,
`kindName`, UTF-8 `pos`/`end`, and `flags`, plus ordered `diagnostics`,
`jsDiagnostics`, and `jsdocDiagnostics` records with `code`, `pos`, `end`,
`category`, `source`, `messageKey`, and `message`. A parser failure is never
counted as a match, including when both parsers fail.

Coverage always keeps the 282-input denominator. If any input is excluded,
`coverage.json` sets `fullCoverage` to `false`, uses
`measurementScope: "matched-subset"`, records `failureClassCounts`, and includes
up to the requested number of mismatch samples. The measurement reports repeat
the same `manifestInputs`, `matchedInputs`, `excludedInputs`, `coverage`,
`fullCoverage`, and `measurementScope` fields, and state how many eligible
inputs were actually timed.

## Usage

Prerequisites are .NET SDK 11.0.101 and a locally available Go 1.27.4
toolchain. The runner never downloads modules or tools; it uses
`GOTOOLCHAIN=local`, `GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off` with the
selected Go 1.27.4 executable. It avoids compiler and MSBuild servers and builds
with `dotnet -m:1 -nr:false`.

Set the two corpus roots through the existing environment variables or the
`-VueRoot` and `-HonoRoot` parameters:

```powershell
$env:TSCS_PARSE_CORPUS_VUE_ROOT = '<vue-root>'
$env:TSCS_PARSE_CORPUS_HONO_ROOT = '<hono-root>'

pwsh eng/bench/parser/run-parser-benchmark.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -Warmup 2 -Batches 5 -Iterations 1
```

For a short self-test of the complete measurement path, use one warmup pass and
one batch; this keeps CPU use small while still locking, verifying, comparing,
and measuring every matched input:

```powershell
pwsh eng/bench/parser/run-parser-benchmark.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -Warmup 1 -Batches 1 -Iterations 1
```

`-VerifyOnly` stops after tree comparison and coverage reporting. `-SkipBuild`
reuses binaries already built under this directory, but still repeats manifest
verification, tree comparison, and measurement. `-RequireFullCoverage` returns
exit code 1 when fewer than 282 inputs match; otherwise a verified subset still
produces a labeled measurement report.

The default upstream resolution first checks the sibling `../upstream/tsc` tree,
then falls back to `.reference/TypeScript/tsc`. An explicit `-Upstream` may point
to either the checkout root or its `internal` directory.

## Measurement methodology

Build time, process startup, manifest checks, verification, tree comparison,
JSON I/O, and artifact writing are outside the timers. Before any warmup, each
measurement process reads its eligible source files into memory, checks their
SHA-256 digests again, decodes the UTF-8 text, and creates parse options. For
each eligible input, both parsers receive the logical file name
`/parse-corpus/<baseName>` with the original extension-derived script kind.

Warmup passes are timed and reported separately under `warmup`, including their
own allocation and collection deltas, and are never included in any median.
Each measured batch runs `Iterations` complete passes over the eligible inputs.
Per-batch records report elapsed nanoseconds, nanoseconds per parse,
allocated bytes, allocated bytes per parse, and collection-count deltas. The
`medians` object reports the median across batches for elapsed time, normalized
time per parse, allocated bytes, normalized bytes per parse, and collections.

The runtimes differ in counter shape because their runtimes expose different
information:

- Go uses `runtime.MemStats.TotalAlloc` deltas for allocated bytes and
  `runtime.MemStats.NumGC` deltas for collection count.
- C# uses `GC.GetTotalAllocatedBytes(precise: true)` deltas for managed
  allocated bytes and raw `GC.CollectionCount(0/1/2)` deltas for collections.

The garbage collector stays enabled with its normal runtime configuration in
both processes. The harness never calls `GC.Collect`, `runtime.GC`, or a GC
disable/mode setter. A work checksum consumes source-file counts, identifier
counts, statement counts, and end offsets returned by every parse so the
measured call cannot be optimized away; computing that checksum walks no syntax
tree and allocates no managed objects inside the timed loop.

## Build and integration details

The C# project has the unique assembly identity `ParserBenchmark` and a normal
`ProjectReference` to `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`.
`ParserBenchmarkFriend.targets` is passed only to that project reference through
`AdditionalProperties` and adds the exact build-scoped item
`InternalsVisibleTo("ParserBenchmark")`. No production source or project file is
modified. The generated friend attribute is visible only in ignored build
output.

The Go module path lives in the upstream module namespace so it can import the
read-only internal parser packages. Before building, the runner creates an
ignored modfile under `.scratch/`, points its `replace` directive at the
explicit upstream checkout, and copies the existing offline `eng/oracle/go.sum`
dependency sums. It then uses `go list` to verify that both the TypeScript
module and `internal/parser` resolve to that exact upstream directory, and
builds with `-mod=readonly -trimpath -buildvcs=false`.

The harness uses compile-time API references only: no reflection, no dynamic
assembly loading, no generated parser, and no alternate parser implementation.

## Artifacts

Generated files stay under the ignored
`eng/bench/parser/.scratch/parser-benchmark/` directory:

- `go-verify.jsonl` and `csharp-verify.jsonl`: one real-parser tree/diagnostic
  record per locked input, or a structured parser failure.
- `eligible.jsonl`: only inputs whose real Go and C# records matched exactly.
- `coverage.json`: matched/excluded counts, 282-input denominator, per-corpus
  breakdown, failure classes, and bounded mismatch samples.
- `go-measure.json` and `csharp-measure.json`: runtime metadata, coverage,
  configuration, warmup, batch samples, medians, and work checksum.
- `report.json`: combined coverage plus both measurement reports in one file.

The reports contain only relative corpus paths and locked digests, plus runtime
and build-independent benchmark metadata.

The benchmark sources carry Apache-2.0 modification notices and reference the
locked `microsoft/TypeScript` v7.1.2 upstream paths.
