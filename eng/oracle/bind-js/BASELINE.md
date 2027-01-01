# JavaScript-family Binder baseline

Measured on 2027-01-02 against the locked microsoft/TypeScript v7.1.2 Go
upstream at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. The C#
baseline is repository commit `1a531ee` plus only the harness files under
`eng/oracle/bind-js/`; no production source was changed. Tooling was Go
1.27.4 and .NET SDK 11.0.101, with C# built in Release using
`-m:1 -nr:false --disable-build-servers` and Go run with the offline settings
from `run-bind-js.ps1`.

## Reproduce

```powershell
pwsh ./eng/oracle/bind-js/run-bind-js.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -MaxFailures 20 -MaxFieldDiffs 20 -ProgressEvery 50
```

The ignored outputs are `.scratch/reports/bind-js.jsonl`,
`.scratch/reports/bind-js-summary.json`,
`.scratch/reports/bind-js-gaps.json`, and
`.scratch/reports/bind-js-failures.jsonl`.

## Locked sample set

The reused `eng/oracle/parse-js/extract` source reproduced the canonical
776-file sample set from upstream test sources:

- 776 files, 86,806 bytes;
- canonical sorted TSV manifest SHA-256
  `9cda6b17fe7ccb5dfc5b860d1c668bb6714bfaca91cd9ac22ea09704a5964f26`;
- 751 `.js`, 16 `.jsx`, 4 `.mjs`, and 5 `.cjs` files.

| Category | Files | Passed | Mismatched | Probe failures | Nodes | Symbols | Tables | Diagnostics | Flows |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `fourslash` | 739 | 739 | 0 | 0 | 13,750 | 3,453 | 1,771 | 5 | 1,649 |
| `parser-commonjs` | 20 | 20 | 0 | 0 | 201 | 74 | 40 | 0 | 22 |
| `parser-jsdoc` | 3 | 3 | 0 | 0 | 115 | 16 | 4 | 0 | 12 |
| `parser-jsdoc-augments` | 10 | 10 | 0 | 0 | 95 | 20 | 20 | 0 | 12 |
| `fuzz` | 3 | 3 | 0 | 0 | 25 | 4 | 2 | 0 | 3 |
| `api-decoder-jsx` | 1 | 1 | 0 | 0 | 9 | 2 | 1 | 0 | 1 |
| **Total** | **776** | **776** | **0** | **0** | **14,195** | **3,569** | **1,838** | **5** | **1,699** |

| Extension | Files | Passed | Failed | Nodes | Symbols | Diagnostics | Flow slots |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `.js` | 751 | 751 | 0 | 14,001 | 3,507 | 5 | 7,937 |
| `.jsx` | 16 | 16 | 0 | 101 | 28 | 0 | 44 |
| `.mjs` | 4 | 4 | 0 | 53 | 14 | 0 | 22 |
| `.cjs` | 5 | 5 | 0 | 40 | 20 | 0 | 16 |
| **Total** | **776** | **776** | **0** | **14,195** | **3,569** | **5** | **8,019** |

Both probes succeeded on all 776 files. The complete schema-3 comparison matched
on every emitted field, with zero mismatches, zero probe failures, zero
timeouts, zero crashes, zero protocol failures, and zero probe errors.

Additional compared totals from the same run:

| Quantity | Value |
| --- | ---: |
| Source symbol counts | 3,569 |
| Symbol records | 3,569 |
| External/synthetic node identities | 4 |
| Flow records | 1,699 |
| Flow slots | 8,019 |
| Module augmentations | 0 |
| Pattern ambient modules | 0 |
| Bind diagnostics | 5 |

The five bind diagnostics were matched in order with their full UTF-8 ranges,
messages, and metadata: four TS2300 `Duplicate identifier` diagnostics and one
TS1344 `A label is not allowed here` diagnostic.

## JSX, CommonJS, and JSDoc coverage

All 16 JSX script-kind samples passed, including the targeted API decoder JSX
sample and the fourslash JSX units. All 20 `TestCommonJSModuleIndicator` cases
passed, and CommonJS module indicators are compared explicitly in the snapshot.
All three targeted JavaScript JSDoc reparse cases, all ten `@extends`
heritage cases, and the broader JSDoc-bearing fourslash set passed.

Supplemental lexical counts across the locked samples (definitions are in
`summary/main.go`) show that the corpus exercises these surfaces:

| Feature | Samples | Occurrences |
| --- | ---: | ---: |
| `require(...)` call pattern | 70 | 82 |
| Literal `module.exports` | 83 | 92 |
| Literal `exports.` | 59 | 73 |
| ES import/export line pattern | 210 | 245 |
| JSDoc `/**` comments | 252 | 460 |
| JSDoc tags in the summary allowlist | 233 | 769 |

These are source-text indicators, not substitute acceptance criteria. They show
that the zero Binder gap result is measured over real CommonJS, module, JSX, and
JSDoc content rather than an empty or trivial corpus.

## Strictness controls

The new summary package's five focused unit tests pass. They verify that strict
coverage fails when manifest records are missing, duplicate or unknown paths are
rejected, false pass records are rejected, mismatch/probe-failure metrics and
failure classes are aggregated without filtering, coordinator totals are
cross-checked, canonical manifest ordering is stable, and altered lock values are
rejected.

An additional ignored negative control wrapped the real C# probe and changed
only the first symbol name in one response after binding. The real coordinator
returned exit code `1`, classified the first difference as `symbol_name` on
field `symbolName`, and the summary recorded one mismatch, one failed record,
and one line in the failures-only JSONL report. The temporary proxy stayed under
ignored `.scratch/` and was not committed. This confirms the strict failure
path is active rather than inferred from the all-pass run.

## Gaps and remaining boundaries

On the locked 776-file slice there are **no observed Binder mismatches or probe
failures**: every failure-class, mismatch-field, first-difference, probe-error,
timeout, crash, and protocol counter in `bind-js-gaps.json` is zero. The
`bind-js-failures.jsonl` file is empty.

The following are coverage boundaries rather than passing claims:

1. The corpus is finite and extracted from real upstream tests. It has broad
   JavaScript syntax plus targeted CommonJS, JSDoc, and JSX cases, but it is not
   an exhaustive generator of every ECMAScript grammar production or diagnostic
   interaction.
2. Schema 3 leaves `FlowList` cell identity/shared tails, `SymbolData` alias
   sharing and checker IDs, and transient Binder instance state outside the
   comparison.
3. Cross-file/program binding, module resolution, and checker state are outside
   this single-file `BindSourceFile` oracle. Parser-owned data such as
   `Node.Parent`, source text, imports, pragmas, and parse diagnostics belongs
   to the parser oracle.
4. This JS sample run naturally produced no module augmentation or pattern
   ambient module entries; those snapshot fields remain compared and are
   exercised by the TypeScript bind-corpus baseline.
5. Diagnostic flags, rerun/repopulation metadata, message chains, and related
   information are compared whenever present, but the five diagnostics observed
   here only populate the core duplicate-identifier and label diagnostic fields.

## Recommended next round

1. Keep `eng/oracle/bind-js/run-bind-js.ps1` as a strict gate for Binder,
   Parser, AST, and scanner changes that can affect JavaScript-family binding.
2. When a regression appears, inspect `bind-js-gaps.json` and
   `bind-js-failures.jsonl` first; rerun with `-DumpDir` to retain full
   Go/C# snapshots for the failing category.
3. Extend coverage only through newly pinned real upstream samples or focused
   diagnostics, preserving the existing 776-file lock and strict no-filter rule.
4. Add separate focused snapshots when the Binder publishes shared flow-list or
   symbol-data identity, transient diagnostics, or program-level binding state
   that the current schema cannot observe.
