# Full-program check corpus baseline

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(715a8bf8d11b6ffac48be74167ea8caefa09e7a7).

This directory contains a Go semantic diagnostic baseline for the locked Vue
and Hono projects, a separate C# Program/Checker initialization progress probe,
and a per-file diagnostic comparison over whatever the C# probe actually
checks. The Go baseline uses the upstream Go compiler's real configuration,
filesystem, bundled-library, Program, checker, and diagnostic APIs. The C#
progress probe measures where the mainline C# implementation currently stops.
The comparison reports every checked C# file against the corresponding file in
the same-version Go full-project observation, while preserving explicit
`unsupported` and `unexpected` groups for incomplete work.

## Components

- `go-probe/main.go`: the fixed two-project Go probe. One process measures Vue
  and then Hono once each, in that order. Its full runtime report includes the
  six-field canonical projection plus additive detailed diagnostic fields
  (message, arguments, chain, related information, and flags) and the checked
  file manifests; the digest and compact baseline remain six-field projections.
- `go-probe/main_test.go`: pure helper tests for path normalization, diagnostic
  ordering/counting, and digest multiplicity. These tests do not open either
  project.
- `verify-baseline/main.go`: independent validation of the full runtime report,
  compact baseline summary, normalization, ordering, counts, statistics,
  detailed diagnostic shape, checked file manifests, and digest. It does not
  load or rerun a Program.
- `run-check-corpus.ps1`: offline builder and single-pass runner. It validates
  the existing graph-corpus lock, builds against the explicit upstream checkout,
  runs the Go probe once, and invokes the independent report verifier.
- `baseline.json`: the committed compact Go baseline generated from the single
  measurement. It contains counts, code distribution, checked-file statistics,
  config hashes, and digest only.
- `CONTRACT.md`: the normalization, ordering, count, digest, and future C#
  differential contract.
- `BASELINE.md`: the observed Go result and its scope limits.
- `CheckCorpusProgramProbe/`: C# Release progress probe with the unique assembly
  name `CheckCorpusProgramProbe`, backed only by the IVT declaration in
  `Core/Checker/Program/CorpusFriend.cs`.
- `run-csharp-progress.ps1`: lock-checked Release builder and runner that reuses
  graph-corpus loading and invokes the mainline C# Program and Checker.
- `compare-csharp-diagnostics/`: Go comparator and unit tests that group C#
  checked files into `checkedMatched`, `checkedDifferent`, `unsupported`, and
  `unexpected`, retaining full diagnostics and field-level differences.
- `run-csharp-diagnostic-compare.ps1`: standalone offline builder and runner
  that invokes the real Go whole-project probe and C# probe once for Vue and
  Hono, then runs the comparator.
- `CSHARP_DIAGNOSTIC_COMPARE.md`: measured comparison results, group rules,
  scope limits, and reproduction commands.
- `verify-minimal-repro.ps1`: verifies that the single-file exported-variable
  reproduction completes source checking with zero diagnostics.
- `minimal-repro/source-diagnostic-entry/`: minimal TypeScript fixture for
  that completed path.
- `csharp-progress.json` and `CSHARP_PROGRESS.md`: compact C# stage measurements,
  exact failure classification, and scope limits.

## Locked inputs

The runner reuses the current graph-corpus inputs without copying them:

- `../project-corpus/locked-corpus/project-lock.json` pins the two config hashes;
- `../parse-corpus/locked-corpus/vue.sha256` and `hono.sha256` pin every locked
  source file and the canonical source-tree digest;
- `../graph-corpus/verify-locked-corpus.ps1 -Corpus all` validates both before
  measurement.

Supply the locked work roots with `-VueRoot` and `-HonoRoot`, with
`TSCS_CHECK_CORPUS_VUE_ROOT` and `TSCS_CHECK_CORPUS_HONO_ROOT`, or with the
existing `TSCS_GRAPH_CORPUS_VUE_ROOT` and `TSCS_GRAPH_CORPUS_HONO_ROOT` variables.
No machine-specific path is stored in this directory.

## Measurement

For each fixed project, the probe:

1. reads `tsconfig.json` and hashes its raw bytes;
2. parses the configuration through `tsoptions.GetParsedCommandLineOfConfigFile`
   with `bundled.WrapFS(osvfs.FS())`;
3. creates the complete Program through `compiler.NewProgram` with
   `SingleThreaded: core.TSTrue`;
4. classifies every Program source file with the real
   `(*compiler.Program).SkipTypeChecking(file, false)` gate;
5. calls `(*compiler.Program).GetSemanticDiagnostics(ctx, nil)` for the full
   Program, which includes per-file bind diagnostics, checker diagnostics,
   comment-directive handling, and include-processor diagnostics;
6. calls `(*compiler.Program).GetGlobalDiagnostics(ctx)` after the semantic
   pass;
7. merges the semantic and global slices with
   `compiler.SortAndDeduplicateDiagnostics`;
8. normalizes each remaining diagnostic to the canonical `file`, `pos`, `end`,
   `code`, `category`, and `source` projection and also records additive detail
   fields for comparison: `len`, formatted `message`, `messageText`,
   `messageKey`, `messageArgs`, `messageChain`, `relatedInformation`, and diagnostic
   flags, then sorts the six-field projection canonically;
9. records counts, diagnostic-code counts, checked-file statistics, the
   normalized checked-file and checked non-declaration file manifests, and a
   deterministic six-field SHA-256 digest.

The fixed configuration and full-program diagnostic sequence match the upstream
default checker-diagnostic harness pattern: full Program semantic diagnostics,
global diagnostics, then upstream sort/deduplication. Positions remain internal
UTF-8 byte offsets; no UTF-16 character index conversion is introduced.

## Outputs

The default runtime outputs are ignored:

- `artifacts/reports/check-corpus-go-report.json`: full normalized observation,
  including the canonically ordered diagnostic records and detailed message
  fields plus checked-file manifests;
- `artifacts/reports/check-corpus-go-summary.json`: the compact summary, unless
  `-BaselineOut` selects the committed baseline path.

Neither output contains source text, host absolute paths, or full-file
snapshots. The compact summary and committed baseline contain no diagnostic
messages or per-diagnostic arrays; the full runtime report retains formatted
diagnostic messages so the C# comparison can check them. File identities use
`bundled:///libs/...`, `<ROOT>/...`, `<EXTERNAL>/...`, or the empty string for
an unlocated diagnostic. The committed `baseline.json` contains only aggregate
counts, histograms, checked-file statistics, config hashes, and the diagnostic
digest.

## Reproduce

Build the probe and verifier without opening either project:

~~~powershell
pwsh eng/oracle/check-corpus/run-check-corpus.ps1 -BuildOnly -VueRoot '<vue-work-root>' -HonoRoot '<hono-work-root>' -Upstream .reference/TypeScript/tsc/internal
~~~

Run the fixed Vue and Hono Projects once in one probe invocation:

~~~powershell
pwsh eng/oracle/check-corpus/run-check-corpus.ps1 -SkipBuild -VueRoot '<vue-work-root>' -HonoRoot '<hono-work-root>'
~~~

Regenerate the compact committed baseline in the same single invocation:

~~~powershell
pwsh eng/oracle/check-corpus/run-check-corpus.ps1 -SkipBuild -VueRoot '<vue-work-root>' -HonoRoot '<hono-work-root>' -BaselineOut eng/oracle/check-corpus/baseline.json
~~~

The runner has no corpus selector, retry loop, or repeat parameter. Every
non-`BuildOnly` invocation builds both corpora once, once each. The runner
forces `GOWORK=off`, `GOPROXY=off`, `GOSUMDB=off`, and `GOTOOLCHAIN=local`, uses a
generated read-only modfile pointing at the explicit upstream checkout, and
checks that `internal/compiler` resolves inside that checkout. It never writes
the upstream tree.

The standalone verifier can revalidate an existing report and summary without
rerunning either project:

~~~powershell
eng/oracle/check-corpus/bin/verify-check-baseline.exe --report eng/oracle/check-corpus/artifacts/reports/check-corpus-go-report.json --baseline eng/oracle/check-corpus/baseline.json
~~~

The committed Go baseline was produced by one measurement of the two fixed
locked projects. The standalone C# progress script remains a separate stage
observation; the new comparison script below consumes the full reports from
both probes and performs the per-file diagnostic comparison.

## C# progress measurement

Build the C# probe against the real Release Core project without running either
corpus:

~~~powershell
pwsh eng/oracle/check-corpus/run-csharp-progress.ps1 -BuildOnly -VueRoot '<vue-work-root>' -HonoRoot '<hono-work-root>'
~~~

Run the fixed Vue and Hono progress measurement and optionally generate the
committed compact summary:

~~~powershell
pwsh eng/oracle/check-corpus/run-csharp-progress.ps1 -SkipBuild -VueRoot '<vue-work-root>' -HonoRoot '<hono-work-root>' -SummaryOut eng/oracle/check-corpus/csharp-progress.json
~~~

Verify the minimal external-module augmentation reproduction:

~~~powershell
pwsh eng/oracle/check-corpus/verify-minimal-repro.ps1 -SkipBuild
~~~

See `CSHARP_PROGRESS.md` for the measured stage counts, the successful
Checker/global-merge progress, the per-file `checked` / `unsupported` /
`unexpected_error` totals, the first unsupported branch distribution, and the
ranked next blockers. External-module augmentation behavior is independently
checked by `eng/verify/checkaugmentation`.

## C# checked-file diagnostic comparison

Run the standalone comparison against the real Release Core project. It builds
the Go probe, verifier, comparator, and `CheckCorpusProgramProbe`, validates the
locked corpus, runs each project once on both sides, and writes full and compact
comparison reports:

~~~powershell
pwsh eng/oracle/check-corpus/run-csharp-diagnostic-compare.ps1 -VueRoot '<vue-work-root>' -HonoRoot '<hono-work-root>' -Upstream .reference/TypeScript/tsc/internal
~~~

The full comparison report is
`artifacts/reports/csharp-diagnostic-compare-report.json`; the compact membership
summary is `artifacts/reports/csharp-diagnostic-compare-summary.json`. Each
corpus carries explicit `checkedMatched`, `checkedDifferent`, `unsupported`, and
`unexpected` groups with per-file diagnostic arrays, including empty arrays for
zero-diagnostic files. `observationComplete` is true only when both Go corpora
succeeded, the C# sweep checked every non-declaration file, and no unsupported
or unexpected entry remains. `matched` additionally requires zero differing
checked files.

See `CSHARP_DIAGNOSTIC_COMPARE.md` for the measured Vue/Hono result and scope
limits.
