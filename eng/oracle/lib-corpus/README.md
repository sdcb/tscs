# Bundled declaration library corpus verification

Source: microsoft/TypeScript v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), read-only upstream
`tsc/internal/bundled/libs`.

Apache-2.0 modifications: this directory adds a reproducible offline acceptance
wrapper for the existing parser differential harness. It neither modifies the
upstream Go source nor introduces another Go or C# probe.

The acceptance run compares every one of the 116 bundled `.d.ts` files as a
whole file between:

- the locked Go parser driven directly by the read-only upstream tree through
  the existing `eng/oracle/parse-corpus` Go probe; and
- the real mainline C# parser through the existing
  `ParseCorpusProbe`.

No parser, scanner, AST walker, or comparison protocol is duplicated here.
`run-lib-corpus.ps1` invokes the existing
`eng/oracle/parse-corpus/run-parse-corpus.ps1` with the complete upstream
`bundled/libs` root and then validates every per-file report record and the
aggregate summary.

No new .NET verifier project or assembly is introduced. The existing
`ParseCorpusProbe` keeps its existing `ProjectReference` to the real Core
project and its exact `InternalsVisibleTo` grant; this directory drives that
existing probe as an external process.

## Components

- `locked-corpus/bundled-libs.sha256`: 116 portable, sorted
  `<sha256>  <relative-path>` entries for the exact upstream inventory.
- `verify-locked-corpus.ps1`: standalone validator for the manifest digest,
  exact file inventory, all file hashes, total byte length, and canonical tree
  SHA-256. It does not copy or modify corpus files.
- `run-lib-corpus.ps1`: strict offline acceptance wrapper. It checks the
  upstream source lock and the 116-file library lock, runs the existing
  `parse-corpus` comparison without filtering, validates the complete report,
  prints minimum per-file issue classes, and enforces the exit code.
- `BASELINE.md`: recorded complete run against the locked upstream and the
  current `port/libcheck` baseline.

All source and documentation comments in this directory are in English.

## Locked corpus

The manifest fixes the complete upstream library corpus:

- files: 116 `.d.ts`
- bytes: 3,870,211
- canonical tree SHA-256 (over sorted `<sha256>  <path>\n` UTF-8/ASCII lines):
  `eb3cac25a861d4eb10c345efd556e60c341832eb006636db42b0b73c8618c96b`

`verify-locked-corpus.ps1` walks every file and directory under the corpus root
without extension or directory exclusions. Missing files, extra files,
reparse points, changed hashes, changed byte length, changed file count, and
manifest digest changes are reported explicitly. It returns `0` for an exact
match, `1` for an inventory or content mismatch, and `2` for configuration,
manifest, or I/O errors.

## Run

From the repository root, using a portable reference path:

    pwsh ./eng/oracle/lib-corpus/run-lib-corpus.ps1 `
      -Upstream .reference/TypeScript/tsc/internal `
      -Report eng/oracle/lib-corpus/.scratch/reports/bundled-libs.jsonl `
      -JsonSummary eng/oracle/lib-corpus/.scratch/reports/bundled-libs-summary.json

When `-Upstream` is omitted, the wrapper selects the sibling
`../upstream/tsc` checkout if present and otherwise falls back to
`.reference/TypeScript/tsc`. The `-Upstream` argument accepts either the
checkout root or its `internal` directory. The default outputs already live
under ignored `eng/oracle/lib-corpus/.scratch/reports/`, so a clean repeatable
run only needs:

    pwsh ./eng/oracle/lib-corpus/run-lib-corpus.ps1

Optional parameters mirror only the existing harness controls that do not
change corpus selection: `-Go`, `-SkipBuild`, `-Report`, `-JsonSummary`,
`-DumpDir`, `-TimeoutSeconds`, `-ProgressEvery`, and `-ShowPasses`. There is
deliberately no file cap, extension override, exclusion, failure cap, fail-fast,
manifest bypass, or Go-only mode in this acceptance wrapper.

Each normal invocation performs these steps:

1. Checks the complete Go upstream source lock with
   `eng/oracle/scripts/verify-upstream.ps1`.
2. Checks the exact 116-file `bundled/libs` manifest and every SHA-256 digest
   with `verify-locked-corpus.ps1`.
3. Invokes the existing `parse-corpus` harness in compare mode against the
   real upstream directory with fixed arguments equivalent to `-Extensions ts`,
   `-MaxFiles 0`, `-MaxFailures -1`, and `-MaxFieldDiffs 1`. Every `.d.ts` file
   has final extension `.ts`, and the exact inventory lock rejects any
   additional file before parsing.
4. Reads all JSON Lines records and the aggregate JSON summary. It requires the
   exact manifest set with no missing, extra, or duplicate files, one `libs`
   root group, 116 processed records, zero mismatches and probe failures, and
   matching Go/C# summary fields for every passing file.
5. Returns `0` only when the coordinator returned `0`, all 116 records passed
   with zero differences, all report checks passed, and `stopped` is false.

The build phase forces offline Go and .NET behavior:
`GOWORK=off`, `GOPROXY=off`, `GOSUMDB=off`, `GOTOOLCHAIN=go1.27.4` (the
existing harness selects and verifies the cached Go 1.27.4 toolchain),
`NUGET_CERT_REVOCATION_MODE=offline`, disabled telemetry and build servers, and
`dotnet -m:1 -nr:false`.

Use `-SkipBuild` to reuse binaries already produced by
`eng/oracle/parse-corpus`; both upstream locks and all 116 comparisons still
run.

## Output

The existing `parse-corpus` coordinator receives `-MaxFailures -1` and
`-MaxFieldDiffs 1`, so every failed file is printed. Mismatches show
`MISMATCH`, failure classes, and the first differing field with Go and C#
values; suppressed later differences are noted. Probe failures show `FAIL`
with the structured probe error. `GROUP` and `SUMMARY` provide whole-batch
counts. Its ignored JSON Lines report stores one complete record per file,
including `status`, `failureClasses`, `firstDifference`, `differences`, and
probe summaries.

The wrapper then prints compact acceptance statistics:

- `LIBCORPUS_FILE_STATS`: expected, processed, passed, mismatched, probe
  failures, failed, missing, and extra file counts.
- `LIBCORPUS_GO_DIFF`: Go and C# successful file counts, total Go AST nodes,
  parse diagnostics, and files with a first difference.
- `LIBCORPUS_ISSUE_CLASSES`: minimum per-file issue classes sorted by name.
  For a mismatch, the class is `firstDifference.class`; for a probe failure it
  is the first sorted class from `failureClasses`. Percentages are not used and
  raw difference counts are not conflated with affected-file counts. The
  per-file console line and `firstDifference` record retain the exact field
  path and values needed to fix the issue.
- `LIBCORPUS_REPORT_PROBLEM`: any inconsistency found while revalidating the
  report or summary.
- `LIBCORPUS_OK` or `LIBCORPUS_FAIL`: final strict acceptance result.

`run-lib-corpus.ps1` returns `0` only for an exact, complete, all-pass run. It
returns `1` for a lock mismatch, any AST/diagnostic mismatch or probe failure,
or any report completeness/consistency failure. It returns `2` for invalid
arguments, upstream resolution/lock invocation failure, build failure, or
report I/O failure.

## Coverage and boundaries

The existing harness compares script kind and every `ForEachChild` preorder
node's depth, child index, numeric kind, kind name, UTF-8 byte positions/end,
and flags, plus ordered `diagnostics`, `jsDiagnostics`, and
`jsdocDiagnostics` fields (`code`, `pos`, `end`, `category`, `source`,
`messageKey`, and localized `message`). The 116 bundled files are valid UTF-8
text and all currently parse with zero Go diagnostics.

This acceptance slice covers the complete bundled library corpus through
`ParseSourceFile`. It does not add alternate parser entry points or change the
existing probes' protocol. No reflection or dynamic code is used.
