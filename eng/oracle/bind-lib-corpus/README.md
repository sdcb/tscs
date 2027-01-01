# Bundled declaration library Binder corpus verification

Source: microsoft/TypeScript v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), read-only upstream
`tsc/internal/bundled/libs` and `tsc/internal/binder`.

Apache-2.0 modifications: this directory adds a reproducible offline acceptance
wrapper that drives the existing Binder differential harness over the locked
bundled declaration corpus. It does not modify the upstream Go source, copy the
input lock, or introduce another Go probe, C# probe, or comparator.

The acceptance run compares every one of the 116 bundled `.d.ts` files as a
whole file between:

- the locked Go upstream `parser.ParseSourceFile` and
  `binder.BindSourceFile` path driven by the existing
  `eng/oracle/bind-corpus/go-probe` and `diff-binder` tools; and
- the real mainline C# `Parser.ParseSourceFile` and
  `TypeScriptCS.Binder.Binder.BindSourceFile` path driven by the existing
  `eng/oracle/bind-corpus/BindCorpusProbe`.

No parser, scanner, AST walker, binder snapshot builder, or comparison protocol
is duplicated here. `run-bind-lib-corpus.ps1` verifies the existing
`eng/oracle/lib-corpus` input lock, passes all 116 locked file paths to the
existing `eng/oracle/bind-corpus/run-bind-corpus.ps1` runner in `-File` mode,
and then validates every per-file report record and the aggregate summary.

This directory deliberately adds no .NET project or assembly. The existing
`BindCorpusProbe` keeps its existing `ProjectReference` to the real
`src/TypeScriptCS.Core` project and its exact `InternalsVisibleTo` grant. The
wrapper drives that existing probe through the existing runner as an external
process.

## Components

- `run-bind-lib-corpus.ps1`: strict offline acceptance wrapper. It resolves the
  read-only upstream, checks the full Go source lock and the reused 116-file
  library lock, invokes the existing Binder harness without filtering, validates
  the complete report and summary, prints compact issue diagnostics, and
  enforces the exit code.
- `README.md`: usage, validation contract, issue reporting, and boundaries.
- `BASELINE.md`: recorded complete run against the locked upstream and the
  current Binder baseline.

All source and documentation in this directory are in English, and modified
files carry an Apache-2.0 modifications notice.

## Reused locked corpus and harness inputs

The wrapper reuses these files directly and never creates a second copy:

- `eng/oracle/lib-corpus/locked-corpus/bundled-libs.sha256`
- `eng/oracle/lib-corpus/verify-locked-corpus.ps1`
- `eng/oracle/bind-corpus/run-bind-corpus.ps1`
- the existing Go probe, C# probe, and `diff-binder` sources under
  `eng/oracle/bind-corpus`
- `eng/oracle/scripts/verify-upstream.ps1` and `eng/oracle/lock/upstream-lock.json`

The locked library corpus fixes all 116 `.d.ts` files:

- files: 116 `.d.ts`
- bytes: 3,870,211
- canonical tree SHA-256 (over sorted `<sha256>  <path>\n` UTF-8/ASCII lines):
  `eb3cac25a861d4eb10c345efd556e60c341832eb006636db42b0b73c8618c96b`

The reused lock validator checks the manifest digest, exact file inventory, all
file hashes, total byte length, file count, and canonical tree SHA-256. The
wrapper does not accept a subset, alternate manifest, extension override, or
additional corpus file.

## Run

From the repository root, using a portable reference path:

    pwsh ./eng/oracle/bind-lib-corpus/run-bind-lib-corpus.ps1 `
      -Upstream .reference/TypeScript/tsc/internal `
      -Report eng/oracle/bind-lib-corpus/.scratch/reports/bundled-libs-binder.jsonl `
      -JsonSummary eng/oracle/bind-lib-corpus/.scratch/reports/bundled-libs-binder-summary.json

When `-Upstream` is omitted, the wrapper selects the sibling
`../upstream/tsc` checkout if present and otherwise falls back to
`.reference/TypeScript/tsc`. The `-Upstream` argument accepts either the
checkout root or its `internal` directory. The default outputs already live
under ignored `eng/oracle/bind-lib-corpus/.scratch/reports/`, so a clean
repeatable run only needs:

    pwsh ./eng/oracle/bind-lib-corpus/run-bind-lib-corpus.ps1

Optional parameters mirror only existing harness controls that do not change
corpus selection: `-Go`, `-SkipBuild`, `-Report`, `-JsonSummary`, `-DumpDir`,
`-TimeoutSeconds`, `-ProgressEvery`, and `-ShowPasses`. There is deliberately
no file cap, file filter, failure cap, fail-fast, manifest bypass, or Go-only
mode in this acceptance wrapper.

Each normal invocation performs these steps:

1. Resolves the explicit or default upstream and verifies the complete Go
   source lock with the existing `eng/oracle/scripts/verify-upstream.ps1`.
2. Checks the exact 116-file `bundled/libs` input lock and every SHA-256 digest
   with the existing `eng/oracle/lib-corpus/verify-locked-corpus.ps1`.
3. Parses the reused manifest and invokes the existing Binder harness in
   compare mode with all 116 sorted absolute paths as `-File` inputs and fixed
   arguments `-MaxFiles 0`, `-MaxFailures -1`, and `-MaxFieldDiffs 1`. The Go
   and C# probes still parse and bind each real file through their real
   mainline entry points.
4. Reads every JSON Lines record and the aggregate JSON summary. It requires
   the exact 116 basename set with no missing, extra, duplicate, or invalid-ID
   records, one `file` group, 116 processed records, zero mismatches, zero probe
   failures, zero unsupported Binder paths, matching Go/C# success and snapshot
   counts, and consistent summary totals and group totals.
5. Returns `0` only when the existing coordinator returned `0`, all 116 records
   passed with zero differences, all report checks passed, `unsupported=0`, and
   `stopped` is false.

The build phase forces offline Go and .NET behavior:
`GOWORK=off`, `GOPROXY=off`, `GOSUMDB=off`, `GOTOOLCHAIN=go1.27.4`,
`NUGET_CERT_REVOCATION_MODE=offline`, disabled telemetry and build servers, and
`dotnet -m:1 -nr:false` inside the existing `bind-corpus` runner. Use
`-SkipBuild` to reuse probe binaries already produced by `eng/oracle/bind-corpus`;
both upstream locks and all 116 comparisons still run.

## Compared Binder snapshot

The existing Binder probes compare full deterministic snapshots produced by
their real mainline implementations. The compared contract covers:

- script kind, source symbol count, and global exports table identity;
- every preorder AST node's depth, child index, kind and name, UTF-8 byte
  `pos`/`end`, flags, declaration/exportable/locals slot presence, symbol link,
  local-symbol link, locals-table link, and next-container link;
- global export, node locals, module export, and symbol members/exports table
  identity, owner, entry order, entry key, and entry symbol link;
- symbol identity, flags, check flags, name, declaration list presence, count,
  order and descriptors, value declaration, parent, members/exports tables, and
  export symbol link; and
- bind diagnostics count and order, code, UTF-8 range, category, source, message
  key, rendered message, message arguments, message chains, and related
  information.

The existing harness normalizes dynamic private-identifier runtime suffixes to
first-occurrence stable IDs in both probes. See
`eng/oracle/bind-corpus/README.md` for the complete probe protocol and failure
class definitions.

## Output and issue classification

The existing coordinator receives `-MaxFailures -1` and `-MaxFieldDiffs 1`, so
every failed file is printed. Full per-file records remain in the JSON Lines
report.

After the coordinator finishes, the wrapper prints:

- `BINDLIBCORPUS_FILE_STATS`: expected, processed, passed, mismatched, probe
  failures, failed, missing, and extra file counts.
- `BINDLIBCORPUS_GO_DIFF`: Go/C# successful file counts, total AST nodes,
  symbol tables, symbol records, diagnostics, and files with a first
  difference.
- `BINDLIBCORPUS_ISSUE_CLASSES`: sorted per-file issue-class counts. For a
  snapshot mismatch, the class comes from `firstDifference.class` with the
  sorted `failureClasses` list as fallback. For a probe failure, it is the first
  sorted `failureClasses` entry.
- `BINDLIBCORPUS_UNSUPPORTED`: the count and classes of C# probe failures whose
  `errorClass` begins with `csharp_not_supported`.
- `BINDLIBCORPUS_MINIMAL_REPRO`: one compact line per observed issue class,
  naming the first affected locked file and either the first differing field,
  path, Go value and C# value, or the probe stage, error class, error type, and
  message. This is enough to pick a single file for a focused reproducer.
- `BINDLIBCORPUS_REPORT_PROBLEM`: any inconsistency found while revalidating
  the report or summary, such as a missing/extra/duplicate record, a schema
  error, a Go/C# count disagreement on a passing file, or a mismatched summary
  aggregate.
- `BINDLIBCORPUS_OK` or `BINDLIBCORPUS_FAIL`: the final strict acceptance
  result.

To reproduce one affected file directly with the reused Binder harness, run:

    pwsh ./eng/oracle/bind-corpus/run-bind-corpus.ps1 `
      -Upstream .reference/TypeScript/tsc/internal `
      -File .reference/TypeScript/tsc/internal/bundled/libs/<file-name> `
      -Report eng/oracle/bind-lib-corpus/.scratch/reports/<repro>.jsonl `
      -JsonSummary eng/oracle/bind-lib-corpus/.scratch/reports/<repro>-summary.json `
      -MaxFailures -1 -MaxFieldDiffs 20

`run-bind-lib-corpus.ps1` returns `0` only for an exact, complete, all-pass run
with zero unsupported paths. It returns `1` for a locked library mismatch, any
snapshot/diagnostic mismatch, any probe failure, any report completeness or
consistency failure, or a nonzero coordinator result. It returns `2` for
invalid arguments, upstream resolution or source-lock failure, build failure,
or report I/O failure.

## Coverage and boundaries

This acceptance slice covers the complete 116-file bundled declaration library
corpus through the real `BindSourceFile` entry and compares the full Binder
snapshot described above. It does not add alternate Binder entry points, test
arbitrary JavaScript/TypeScript projects, or change the existing probes'
protocol. No reflection or dynamic code is used.

All 116 files in this locked corpus complete both binders without an unsupported
path. This corpus does not exercise the known JavaScript/CommonJS and
assignment-declaration `Bind` branches recorded as `csharp_not_supported` in the
separate Vue/Hono baseline under `eng/oracle/bind-corpus/BASELINE.md`; a pass
here does not claim support for those paths. If any locked library later
reaches an unsupported C# path, this wrapper reports its class, stage, type,
message, and first affected file in `BINDLIBCORPUS_UNSUPPORTED` and
`BINDLIBCORPUS_MINIMAL_REPRO`, and returns failure.
