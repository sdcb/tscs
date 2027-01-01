# JavaScript-family Binder oracle

Apache-2.0 modifications: original lock-enforced driver, gap summarizer, and
reproducible baseline for comparing the locked Go Binder with the TypeScriptCS
Binder on real JavaScript-family samples. The upstream source is
microsoft/TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7` under
`.reference/TypeScript/tsc/internal`.

This directory compares the real Go `binder.BindSourceFile` entry with the
real C# `TypeScriptCS.Binder.Binder.BindSourceFile` entry over the locked
real JavaScript, JSX, CommonJS, and JSDoc corpus from
`eng/oracle/parse-js`. It reuses the existing
`eng/oracle/bind-corpus` Go probe, C# probe, snapshot validator,
comparator, and coordinator without modifying them. The shared C# project keeps
its existing unique `BindCorpusProbe` assembly identity and narrow
`InternalsVisibleTo` boundary; this directory adds no replacement probe or
fallback binding path.

## Components

- `run-bind-js.ps1`: end-to-end lock validator, offline Release builder,
  persistent Go/C# differential runner, and gap report generator.
- `parse-js-lock.json`: machine-readable copy of the canonical 776-file
  parse-js sample lock, including the exact sorted-manifest SHA-256, byte count,
  category counts, and script-kind counts.
- `summary/main.go`: independent report validator and gap aggregator. It
  verifies coverage, identity, status consistency, the parse-js lock, sample
  digests, and the coordinator summary before writing aggregate statistics and
  strict failure details.
- `summary/main_test.go`: focused tests for failure aggregation, mandatory
  complete coverage, duplicate/unknown record rejection, false-pass rejection,
  coordinator cross-checking, canonical manifest hashing, and lock validation.
- `BASELINE.md`: measured 2027-01-02 baseline, coverage statistics,
  strictness controls, remaining boundaries, and next steps.

All generated binaries, extracted samples, build intermediates, and reports stay
under this directory's ignored `bin/`, `.scratch/`, and
`.scratch/dotnet/` paths. The extractor and probe projects remain read-only
inputs at build time.

## Locked corpus and extraction

The runner resolves either the TypeScript `tsc` root or its `internal`
directory and verifies the repository upstream tree lock first. It then builds
the existing `eng/oracle/parse-js/extract` source into this directory's ignored
`bin/` folder and extracts samples into `.scratch/samples/` with its TSV
manifest at `.scratch/samples-manifest.tsv`.

Before either probe starts, the runner enforces the complete parse-js lock:

- exactly 776 sample files and 86,806 source bytes;
- exact per-file byte counts and SHA-256 digests from the generated TSV;
- exact directory contents with no missing or extra files;
- script kinds `js=751`, `jsx=16`, `mjs=4`, `cjs=5`;
- categories `fourslash=739`, `parser-commonjs=20`,
  `parser-jsdoc=3`, `parser-jsdoc-augments=10`, `fuzz=3`,
  and `api-decoder-jsx=1`;
- canonical sorted TSV SHA-256
  `9cda6b17fe7ccb5dfc5b860d1c668bb6714bfaca91cd9ac22ea09704a5964f26`.

The canonical digest covers the per-sample hashes, so it also pins the embedded
fuzz corpus files under upstream `testdata` that the general upstream tree
lock excludes. A coordinator-compatible SHA-256 manifest is generated at
`.scratch/samples-lock.sha256`, and the shared bind-corpus coordinator and
both probes independently validate every sample hash again.

## Build and run

From the repository root:

```powershell
pwsh ./eng/oracle/bind-js/run-bind-js.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -MaxFailures 20 -MaxFieldDiffs 20 -ProgressEvery 50
```

When `-Upstream` is omitted, the script uses the sibling `../upstream/tsc`
checkout when present and otherwise falls back to
`.reference/TypeScript/tsc`. Portable examples in this repository use the
`.reference/TypeScript/tsc/internal` spelling.

The default run writes:

- `.scratch/reports/bind-js.jsonl`: every per-file coordinator outcome;
- `.scratch/reports/bind-js-summary.json`: coordinator aggregate summary;
- `.scratch/reports/bind-js-gaps.json`: independently validated gap statistics;
- `.scratch/reports/bind-js-failures.jsonl`: raw coordinator records for failures
  only; an empty file when every sample passes.

Useful options:

- `-SkipBuild` reuses tools already built under this directory's `bin/`
  and `.scratch/dotnet/`; upstream verification, extraction, and lock validation
  still run.
- `-Report`, `-JsonSummary`, `-GapSummary`, `-FailuresReport`, and
  `-DumpDir` override output locations.
- `-MaxFiles`, `-MaxFailures`, `-MaxFieldDiffs`, `-ProgressEvery`,
  `-TimeoutSeconds`, `-ShowPasses`, and `-FailFast` are forwarded to the
  shared coordinator. A partial run is accepted by the summary only when
  requested through `-MaxFiles` or `-FailFast`, and is marked incomplete.

Builds are offline and Release-only for C#:

- Go commands run with `GOWORK=off`, `GOPROXY=off`, `GOSUMDB=off`, and
  `GOTOOLCHAIN=local` using the resolved Go 1.27+ executable. The runner creates
  an ignored module file, verifies that both the module and `internal/binder`
  resolve to the explicit upstream checkout, then builds `go-probe` and
  `diff-binder` into `bin/`.
- The existing `BindCorpusProbe` project is built with
  `dotnet build -c Release -m:1 -nr:false --disable-build-servers` and an
  `--artifacts-path` rooted at `.scratch/dotnet`, so all C# outputs and
  intermediates remain inside this directory.

Exit codes are strict: `0` means all dispatched samples passed, `1` means at
least one mismatch or probe failure was recorded, and `2` means invalid
configuration, lock failure, build/start failure, or report validation failure.
The runner always preserves the coordinator's `1` result.

## Compared Binder snapshot

Both probes call their real parser first and then their real single-file
`BindSourceFile` entry. Schema version 3 from
`eng/oracle/bind-corpus` compares:

- source script kind, bound state, symbol count, source symbol/locals links,
  external and CommonJS module indicators, global exports, module augmentations,
  and pattern ambient modules;
- every preorder AST node's identity, depth, child index, kind, UTF-8 byte range,
  flags, declaration/exportable/locals slot presence, symbol/local/locals/container
  links, next-container descriptor, and all four flow-node slots;
- canonical symbol/table ownership, table entry order and symbols, symbol flags,
  names, declarations, value declaration, parent/member/export links, and export
  symbol links;
- flow-node identity, 32-bit flags, associated node, antecedents, switch-clause
  boundaries, and reduce-label data;
- every bind diagnostic in order, including code, UTF-8 range, category, source,
  message key/text/rendered message, file identity, flags, repopulation data, args,
  message chains, and related information.

Private-identifier runtime suffixes are normalized to first-occurrence stable IDs
in both probes. Golden outputs are never stored or auto-accepted.

## Strict gap reporting

The shared coordinator already returns `1` and records every mismatch or probe
failure in JSON Lines. The summary tool adds an independent consistency gate:

- it rejects unknown, duplicate, or out-of-order report records and rejects any
  missing manifest sample unless partial execution was explicitly requested;
- it rejects inconsistent statuses, such as a `pass` carrying failure data or a
  `mismatch` without a first difference;
- it recomputes totals and metrics from the JSON Lines report and verifies every
  total and failure-class count against the coordinator's JSON summary;
- it verifies the TSV lock again, verifies every sample file digest before feature
  counting, and never converts a non-pass result to a pass.

`bind-js-gaps.json` contains totals, breakdowns by manifest category,
extension, and script kind, failure-class and first-difference counts, probe error
classes/stages, and a `gaps` item for every failed file.
`bind-js-failures.jsonl` preserves the exact failed coordinator records.
Truncated per-file difference lists are identified by
`filesWithTruncatedDifferences`; aggregate `mismatchFields` comes from the
coordinator summary rather than the truncated detail list.

Supplemental lexical feature counts cover CommonJS and JSDoc usage in the locked
samples. They use the literal/regex definitions in `summary/main.go`; for
example, `exportsDotOccurrences` is every literal `exports.` substring,
including the suffix of a longer `module.exports.` property access.

## Run the summary tests

```powershell
Push-Location ./eng/oracle/bind-js/summary
try {
  $env:GOWORK = 'off'
  $env:GOPROXY = 'off'
  go test ./...
}
finally {
  Pop-Location
}
```

## Comparison boundary

This oracle owns single-file Binder equivalence on the parse-js sample slice.
It inherits the bind-corpus schema-3 boundaries: `FlowList` cell sharing and
shared-tail identity, `SymbolData` sharing and checker IDs, transient Binder
instance state after return, cross-file/program merging, module resolution,
and parser-owned AST detail such as `Node.Parent`, source text, imports,
pragmas, and parse diagnostics are outside the compared snapshot. The corpus is
real and locked but finite (776 files, with 16 `.jsx`, 20 targeted CommonJS
cases, and 13 targeted JSDoc reparse cases plus JSDoc-bearing fourslash units);
it does not claim exhaustive language coverage.
