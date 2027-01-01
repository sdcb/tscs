# Locked check-corpus Go baseline

Measured on 2027-01-02 against microsoft/TypeScript v7.1.2 commit
715a8bf8d11b6ffac48be74167ea8caefa09e7a7.

This is an upstream Go semantic observation. No C# semantic observation or
Go/C# comparison is part of this baseline. A result of zero diagnostics is the
Go API result for these locked inputs; it is not evidence of C# parity. C#
Program/Checker initialization progress is tracked separately in
`CSHARP_PROGRESS.md`.

## Locked input identity

The existing graph-corpus verifier validated the project lock and both parse
source manifests before the single measurement:

| Corpus | Locked project source files | Source tree SHA256 | tsconfig SHA256 |
| --- | ---: | --- | --- |
| vue | 125 | ac5197f7ec0860ef4fd810a1106aea12c2acc1f6d6915a7e6c0bd8eb0977431e | c5a7fc52ed207d85555e614d6799ed62abf1d9a677fd2106bb6f72fd0c8c25b4 |
| hono | 157 | 377720eb9180b29f062f0c828c5ab118bce4bbb32bace3005b0a2b7c6b8dfc3c | 763e640bba81e83d1f3e4fd413e472f66d16f7e49e014f9c5691f76f24066bb5 |

Both configurations set `skipLibCheck: true` and `noEmit: true`. The full
Programs also contain bundled standard libraries and resolved external package
declarations, so their total file counts exceed the locked project source
manifests.

## Measured result

The fixed probe invocation processed Vue and then Hono once each, single
threaded, in one process. Both Program builds succeeded with zero configuration
diagnostics.

| Corpus | Program files | Checked | Skipped | Semantic | Global | Merged diagnostics | Diagnostic files | Checked files without diagnostics |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| vue | 307 | 124 | 183 | 0 | 0 | 0 | 0 | 124 |
| hono | 331 | 157 | 174 | 0 | 0 | 0 | 0 | 157 |

All 281 checked files have upstream `ScriptKind` 3 (TS). There are no checked
declaration, bundled-library, or external-library files under the locked
`skipLibCheck` configuration. Both final diagnostic arrays are empty and
therefore have no diagnostic codes or categories. The empty-list digest for
both corpora is:

~~~text
e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855
~~~

## Checked-file statistics

| Corpus | Checked declaration | Checked non-declaration | Checked library | Checked external library | Checked project | Skipped declaration | Skipped library | Skipped external library | Locationless diagnostics |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| vue | 0 | 124 | 0 | 0 | 124 | 183 | 48 | 164 | 0 |
| hono | 0 | 157 | 0 | 0 | 157 | 174 | 65 | 111 | 0 |

Library and external-library flags are independent and can overlap, so the
skipped breakdown is not intended to add to the skipped total. Vue has one
locked declaration file (`packages/global.d.ts`) among its 125 project sources;
it is skipped, leaving 124 checked project TS files. All 157 locked Hono project
TS sources are checked.

## Verification and limits

- Offline `-BuildOnly` passed after resolving the generated modfile's
  `internal/compiler` package to the explicit upstream checkout.
- The pure helper Go tests passed before measurement and did not open either
  project.
- The single measurement invocation returned
  `CHECK_CORPUS_BASELINE_OK corpora=2 diagnostics=0 checkedFiles=281` and
  `CHECK_CORPUS_GO_MEASURED_ONCE corpora=2 comparedWithCsharp=false`.
- The independent verifier rechecked the full ignored report against
  `baseline.json`, including schema, exact config hashes, Program file totals,
  checked-file arithmetic, normalization, canonical order, counts, and digest.

The full runtime report and summary are ignored under `artifacts/reports/`.
Only the compact aggregate `baseline.json` is committed. It contains no source
text, diagnostic messages, host paths, or large diagnostic snapshot.

This baseline covers full-Program semantic and global checker diagnostics only.
It does not baseline syntax diagnostics, option diagnostics, declaration emit
diagnostics, suggestions, emit output, incremental updates, watch behavior, or
any C# behavior.
