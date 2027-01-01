# Bundled declaration library Binder corpus baseline

Measured on 2027-01-02 against:

- Go upstream: microsoft/TypeScript v7.1.2, commit
  `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.
- C# baseline: the real mainline `TypeScriptCS.Core` Binder and
  `BindCorpusProbe` on the current migration branch.
- Locked corpus: all 116 `.d.ts` files under read-only
  `tsc/internal/bundled/libs`, 3,870,211 bytes, manifest tree SHA-256
  `eb3cac25a861d4eb10c345efd556e60c341832eb006636db42b0b73c8618c96b`.
- Reused harness: `eng/oracle/bind-corpus` Binder probes and comparator,
  consuming the input lock owned by `eng/oracle/lib-corpus`.

## Reproduce

    pwsh ./eng/oracle/bind-lib-corpus/run-bind-lib-corpus.ps1 `
      -Upstream .reference/TypeScript/tsc/internal `
      -Report eng/oracle/bind-lib-corpus/.scratch/reports/bundled-libs-binder.jsonl `
      -JsonSummary eng/oracle/bind-lib-corpus/.scratch/reports/bundled-libs-binder-summary.json

The default run without arguments also resolves the sibling read-only upstream
`../upstream/tsc/internal` when present. No machine-specific path is recorded in
the script, lock, or documentation.

## Result

| Metric | Count |
| --- | ---: |
| Expected `.d.ts` files | 116 |
| Processed file records | 116 |
| Passed | 116 |
| Mismatched | 0 |
| Probe failures | 0 |
| Failed | 0 |
| Unsupported C# paths | 0 |
| Go successes | 116 |
| C# successes | 116 |
| Compared Go AST nodes | 186,915 |
| Compared symbol tables | 12,103 |
| Compared symbol records | 43,129 |
| Go source symbols | 43,129 |
| Go bind diagnostics | 0 |
| Files with a first difference | 0 |
| Missing / extra / duplicate file records | 0 / 0 / 0 |

The existing coordinator reported:

    GROUP file kind=file files=116 passed=116 mismatched=0 probeFailures=0 failed=0 timeouts=0 crashes=0 protocolFailures=0 probeErrors=0 goOk=116 csharpOk=116 nodes=186915 tables=12103 symbols=43129 diagnostics=0
    SUMMARY mode=compare files=116 passed=116 mismatched=0 probeFailures=0 failed=0 timeouts=0 crashes=0 protocolFailures=0 probeErrors=0 goOk=116 csharpOk=116 nodes=186915 tables=12103 symbols=43129 diagnostics=0 detailsPrinted=0

The strict acceptance wrapper reported:

    BINDLIBCORPUS_FILE_STATS expected=116 processed=116 passed=116 mismatched=0 probeFailures=0 failed=0 missing=0 extra=0
    BINDLIBCORPUS_GO_DIFF goOk=116 csharpOk=116 nodes=186915 tables=12103 symbols=43129 diagnostics=0 firstDifferences=0
    BINDLIBCORPUS_ISSUE_CLASSES none
    BINDLIBCORPUS_UNSUPPORTED count=0 classes=none
    BINDLIBCORPUS_OK files=116 passed=116 mismatched=0 failed=0 firstDifferences=0 unsupported=0 nodes=186915 tables=12103 symbols=43129 diagnostics=0

The command returned exit code `0`.

## Issues and minimal reproductions

There are no issue classes for the locked 116-file corpus: no node, binding
slot, link, table, symbol, declaration, diagnostic, probe, or unsupported-path
differences were observed, so no minimal reproducer file exists for this run.
The wrapper emitted no `BINDLIBCORPUS_MINIMAL_REPRO` or
`BINDLIBCORPUS_REPORT_PROBLEM` lines.

When a future regression occurs, the existing coordinator prints every failed
file and its first difference. The JSON Lines report retains the exact
`firstDifference`, `failureClasses`, probe summaries, and diagnostic message.
`run-bind-lib-corpus.ps1` prints `BINDLIBCORPUS_ISSUE_CLASSES`,
`BINDLIBCORPUS_UNSUPPORTED`, and one `BINDLIBCORPUS_MINIMAL_REPRO` line per
class naming the first affected file. To isolate that file, rerun the existing
`eng/oracle/bind-corpus/run-bind-corpus.ps1` with a single `-File` argument as
shown in `README.md`.

## Unsupported paths and limits

No unsupported path was reached by the 116 bundled `.d.ts` files. This result
is limited to their real parse-and-bind snapshots through `BindSourceFile`.
Separate Vue/Hono Binder verification still records the known
`csharp_not_supported` path for JavaScript/CommonJS and assignment-declaration
binding, as documented in `eng/oracle/bind-corpus/BASELINE.md`; that path is not
covered or cleared by this library corpus run.

Keep `run-bind-lib-corpus.ps1` as a repeatable regression gate after Binder or
probe changes. No core source change was required for this slice.
