# C# checked-file diagnostic comparison

Measured on 2027-01-02 against microsoft/TypeScript v7.1.2 commit
715a8bf8d11b6ffac48be74167ea8caefa09e7a7 with the real
`TypeScriptCS.Core` Release build (`net11.0`). The Go observation and C#
observation each ran once for Vue and once for Hono.

Apache-2.0 modifications: this slice consumes the real full-project Go report
and the real per-file C# checker diagnostics from the progress probe, then
compares them without treating unsupported files or unexpected failures as
completed.

## Scope

The Go side is one full-Program observation per locked project:

1. `Program.GetSemanticDiagnostics(ctx, nil)`;
2. `Program.GetGlobalDiagnostics(ctx)`;
3. upstream `SortAndDeduplicateDiagnostics`;
4. diagnostics grouped by normalized source-file identity for file-level
   comparison.

The C# side is the current `CheckCorpusProgramProbe` source sweep. For every
non-declaration source file it calls the real `Checker.GetDiagnostics(file)` and
records `checked`, `unsupported`, or `unexpected_error`. Only files recorded as
`checked` are compared with the corresponding file in the Go whole-project
diagnostic set. The full report retains the actual diagnostic records; it does
not synthesize results from counts or from the committed Go baseline.

Each compared diagnostic checks these fields recursively through message chains
and related information:

`file`, `pos`, `end`, `len`, `code`, `category`, `source`, `message`,
`messageText`, `messageKey`, `messageArgs`, `messageChain`, `relatedInformation`,
`reportsUnnecessary`, `reportsDeprecated`, `skippedOnNoEmit`, `repopulateInfo`.

Positions are the upstream half-open internal UTF-8 byte ranges. Project roots
are normalized to `<ROOT>`, virtual libraries keep `bundled:///libs/...`, and
messages and message arguments replace project-root text with `<ROOT>`.

## Group semantics

The comparison report contains four arrays and matching counts for each fixed
corpus plus totals across both corpora:

- `checkedMatched`: the C# file completed and its ordered diagnostic array
  matches the Go whole-project diagnostics for the same file. Both arrays and
  their counts are retained, including `[]` and `0` for zero-diagnostic files.
- `checkedDifferent`: the C# file completed but its ordered diagnostics differ.
  The entry retains both complete arrays and lists every differing field,
  nested field path, diagnostic index, Go value, and C# value.
- `unsupported`: C# reached an explicit unsupported boundary. The entry retains
  the C# classification, branch, method, source location, and the corresponding
  Go diagnostics so the missing behavior remains visible.
- `unexpected`: C# raised an unexpected exception, a Go corpus failed, required
  full-report data was missing, checked-file membership disagreed, or an
  unlocated/out-of-scope Go diagnostic needed reporting. Such files are never
  counted as matched or complete.

`observationComplete` is true only when both corpora succeeded on Go, the C#
sweep checked every non-declaration candidate, and neither `unsupported` nor
`unexpected` is populated. `matched` additionally requires zero
`checkedDifferent` entries. A valid comparison with unsupported or differing
files still writes its report, but both flags remain false.

## Locked Vue/Hono result

| Corpus | Non-declaration attempted | C# checked | `checkedMatched` | `checkedDifferent` | `unsupported` | `unexpected` |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| vue | 124 | 0 | 0 | 0 | 124 | 0 |
| hono | 157 | 19 | 19 | 0 | 138 | 0 |
| total | 281 | 19 | 19 | 0 | 262 | 0 |

Both Go corpora completed with zero diagnostics, matching the committed Go
baseline: Vue has 124 checked project files and Hono has 157. All 19 C#
`checkedMatched` entries are Hono files with zero diagnostics. Each entry in the
full report contains `goDiagnosticCount: 0`, `csharpDiagnosticCount: 0`,
`goDiagnostics: []`, and `csharpDiagnostics: []`.

The observed overall state is:

```text
outcome=unsupported observationComplete=false matched=false
checkedMatched=19 checkedDifferent=0 unsupported=262 unexpected=0
```

The 262 unsupported files remain incomplete and are listed individually in
the report. No unexpected C# exception occurred on either locked project.

## Reproduction

Build all participants against the real Release Core project without running a
project:

~~~powershell
pwsh eng/oracle/check-corpus/run-csharp-diagnostic-compare.ps1 -BuildOnly -VueRoot '<vue-work-root>' -HonoRoot '<hono-work-root>' -Upstream .reference/TypeScript/tsc/internal
~~~

Run the standalone measurement and comparison:

~~~powershell
pwsh eng/oracle/check-corpus/run-csharp-diagnostic-compare.ps1 -SkipBuild -VueRoot '<vue-work-root>' -HonoRoot '<hono-work-root>'
~~~

The standalone script performs the lock check, builds when not skipped, runs
the Go probe once and the C# probe once on each fixed input, validates the Go
report with the existing verifier when Go succeeds, invokes the comparator, and
checks report accounting before printing the corpus and overall summaries.

Default ignored outputs are:

- `artifacts/reports/csharp-diagnostic-compare-report.json`: full per-corpus
  groups, full Go/C# diagnostic arrays, complete field differences, failure
  details, and scope metadata;
- `artifacts/reports/csharp-diagnostic-compare-summary.json`: counts plus the
  ordered file membership of all four groups;
- `artifacts/reports/check-corpus-go-report.json` and
  `artifacts/reports/csharp-progress-report.json`: the two source observations
  consumed by the comparator.

The comparator can also be invoked directly on existing full reports:

~~~powershell
eng/oracle/check-corpus/bin/compare-csharp-diagnostics.exe --go-report eng/oracle/check-corpus/artifacts/reports/check-corpus-go-report.json --csharp-report eng/oracle/check-corpus/artifacts/reports/csharp-progress-report.json --report eng/oracle/check-corpus/artifacts/reports/csharp-diagnostic-compare-report.json --summary eng/oracle/check-corpus/artifacts/reports/csharp-diagnostic-compare-summary.json
~~~

Passing the compact C# summary instead of the full report fails explicitly
because it has no `sourceCheckSweep.files` diagnostic detail.

## Compatibility and scope limits

- `run-check-corpus.ps1`, `run-csharp-progress.ps1`, and
  `verify-minimal-repro.ps1` retain their command lines and compact outputs.
- The Go compact baseline and `diagnosticDigest` remain the original six-field
  projection; detailed message fields and checked-file manifests are additive
  fields in the full runtime report only.
- The C# probe's compact progress summary still strips `files`; only its full
  stdout report now includes each file's `diagnostics` array.
- The comparison is narrower than a future full-Program C# semantic report. It
  compares the current per-file `Checker.GetDiagnostics(file)` result and does
  not yet apply the complete Go Program bind, directive, include-processor, and
  global-diagnostic pipeline on C#.
- Go locationless/global diagnostics are outside checked-file scope and are
  surfaced in `unexpected` with full records rather than silently ignored.
  Go-checked declaration files are outside the C# non-declaration sweep and are
  tracked by explicit declaration counts.
- The locked Vue/Hono projects have zero Go diagnostics, so their real matched
  entries exercise zero-diagnostic equality. Comparator unit tests exercise
  matching and differing nonzero diagnostics, nested message/related fields,
  unsupported files, unexpected failures, missing checked files, and refusal
  to compare a compact summary as a full report.

The next comparison milestone is a C# full-Program semantic observation using
the same six-field projection and digest as Go, followed by global diagnostic
detail parity. Until the 262 unsupported Hono/Vue files are implemented, the
overall comparison must remain `observationComplete=false` and `matched=false`.
