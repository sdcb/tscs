# Bundled declaration library corpus baseline

Measured on 2027-01-02 against:

- Go upstream: microsoft/TypeScript v7.1.2, commit
  `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.
- C# baseline: `port/libcheck` at commit
  `c664c22` (`Add public read-only source parsing API`).
- Locked corpus: all 116 `.d.ts` files under read-only
  `tsc/internal/bundled/libs`, 3,870,211 bytes, manifest tree SHA-256
  `eb3cac25a861d4eb10c345efd556e60c341832eb006636db42b0b73c8618c96b`.

## Reproduce

    pwsh ./eng/oracle/lib-corpus/verify-locked-corpus.ps1 `
      -Root .reference/TypeScript/tsc/internal/bundled/libs

    pwsh ./eng/oracle/lib-corpus/run-lib-corpus.ps1 `
      -Upstream .reference/TypeScript/tsc/internal `
      -Report eng/oracle/lib-corpus/.scratch/reports/bundled-libs.jsonl `
      -JsonSummary eng/oracle/lib-corpus/.scratch/reports/bundled-libs-summary.json

In this workspace the runner used the explicit read-only sibling upstream
`../upstream/tsc/internal`; no machine-specific path is recorded in the
scripts, manifest, or documentation.

## Result

| Metric | Count |
| --- | ---: |
| Expected `.d.ts` files | 116 |
| Processed file records | 116 |
| Passed | 116 |
| Mismatched | 0 |
| Probe failures | 0 |
| Failed | 0 |
| Go successes | 116 |
| C# successes | 116 |
| Compared Go AST nodes | 186,915 |
| Go parse diagnostics | 0 |
| Files with a first difference | 0 |
| Missing / extra / duplicate file records | 0 / 0 / 0 |

The strict acceptance output was:

    GROUP libs kind=root files=116 passed=116 mismatched=0 probeFailures=0 failed=0 goOk=116 csharpOk=116 nodes=186915 diagnostics=0
    SUMMARY mode=compare files=116 passed=116 mismatched=0 probeFailures=0 failed=0 goOk=116 csharpOk=116 nodes=186915 diagnostics=0 detailsPrinted=0
    LIBCORPUS_FILE_STATS expected=116 processed=116 passed=116 mismatched=0 probeFailures=0 failed=0 missing=0 extra=0
    LIBCORPUS_GO_DIFF goOk=116 csharpOk=116 nodes=186915 diagnostics=0 firstDifferences=0
    LIBCORPUS_ISSUE_CLASSES none
    LIBCORPUS_OK files=116 passed=116 mismatched=0 failed=0 firstDifferences=0 nodes=186915 diagnostics=0

The command returned exit code `0`.

## Minimal issue classification

There are no issue classes for the locked 116-file corpus: no AST kind, range,
flags, structure, script-kind, diagnostic, or probe failures were observed.
When a future regression occurs, the existing coordinator prints every failed
file and its first difference, the JSON Lines report retains the exact
`firstDifference` object, and `run-lib-corpus.ps1` prints per-file counts under
`LIBCORPUS_ISSUE_CLASSES` and returns non-zero.

## Limits and next step

The existing probes cover `ParseSourceFile` for the fixed extension set and
compare all syntax children plus the three diagnostic arrays. They intentionally
do not cover unrelated parser entry points or lazy JSDoc tree traversal outside
the reported node/diagnostic contract. No gap was found within this 116-file
whole-file corpus slice, so no parser change is required here. Keep
`run-lib-corpus.ps1` as a repeatable regression gate after parser changes.
