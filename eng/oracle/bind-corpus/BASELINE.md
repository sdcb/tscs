# Binder corpus baseline

Measured on 2027-01-02 against:

- Go upstream: microsoft/TypeScript v7.1.2 commit
  `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.
- Locked manifests reused from `eng/oracle/parse-corpus/locked-corpus`:
  `vue` with 125 source files and `hono` with 157 source files (282 total).
- Both probes invoke their real parser and their real `BindSourceFile` entry.
  Every manifest file is dispatched; failures are not filtered.

## Reproduce

Set the two corpus roots so no machine-specific path is stored in the
repository, then run the Release builder and comparator:

```powershell
$env:TSCS_PARSE_CORPUS_VUE_ROOT = '<vue-root>'
$env:TSCS_PARSE_CORPUS_HONO_ROOT = '<hono-root>'

pwsh ./eng/oracle/bind-corpus/run-bind-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -Report eng/oracle/bind-corpus/.scratch/reports/compare-282.jsonl `
  -JsonSummary eng/oracle/bind-corpus/.scratch/reports/compare-282-summary.json `
  -MaxFailures 0 -MaxFieldDiffs 20 -ProgressEvery 50
```

The runner invokes the shared `parse-corpus/verify-locked-corpus.ps1` before
execution. The coordinator also validates every manifest hash before it starts
either probe. A 30-second timeout applies independently to each probe response.

## Complete locked run

| Group | Files | Go bound | C# bound | Passed | Mismatched | Probe failures | Timeouts | Crashes | Protocol failures | Probe errors |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `vue` | 125 | 125 | 39 | 39 | 0 | 86 | 0 | 0 | 0 | 86 |
| `hono` | 157 | 157 | 104 | 104 | 0 | 53 | 0 | 0 | 0 | 53 |
| Total | 282 | 282 | 143 | 143 | 0 | 139 | 0 | 0 | 0 | 139 |

All 282 Go responses succeeded. All 282 C# responses reached the `bind` stage:
143 returned a bound snapshot and 139 returned an explicit
`csharp_not_supported` response at that stage. No parsed file was skipped.

For the 143 passing files, the snapshots matched in full: 71,541 AST node
bindings, 2,309 symbol tables, 9,459 symbols/declarations, and every diagnostic
field compared by the coordinator. Across all 282 Go snapshots the probe
records 255,334 nodes, 7,474 tables, and 30,315 symbols.

## Remaining C# failure class

All 139 probe failures have the same classification and location:

| Field | Value |
| --- | --- |
| `failureClasses` | `csharp_not_supported` |
| `errorStage` | `bind` |
| `errorType` | `System.NotSupportedException` |
| Output | `JavaScript/common assignment-declaration binding is not yet ported.` |

The C# `Bind` dispatch raises this exception when a `BinaryExpression` has a
non-`None` `GetAssignmentDeclarationKind`. This includes the unported
JavaScript/CommonJS, `this`-property, and property assignment-declaration
binding paths. The 86 Vue and 53 Hono failures are therefore one missing binder
slice rather than snapshot mismatches.

The ignored JSON Lines report contains one record per file with group, relative
path, status, sorted failure classes, per-probe status/counts, first difference,
and bounded difference list. The ignored summary records per-group counts and
the aggregate `failureClasses` and `mismatchFields` maps.

## Direct bind-diagnostic check

The locked corpus contains no bind diagnostics, so the same real probes were
also run on an ignored temporary TypeScript file containing two block-scoped
`x` declarations. Both probes returned `pass` with two TS2451 diagnostics in
the same order: matching code, category, source, message key, rendered message,
argument `x`, empty chains/related lists, UTF-8 ranges `4..5` and `15..16`.
This exercises the diagnostic comparison path through both real
`BindSourceFile` implementations.

## Next integration step

Port the `GetAssignmentDeclarationKind` branch of the Go binder's
`BinaryExpression` dispatch, including binding the resulting declaration to the
correct local, export, property, or `this` symbol and its flow state. Rerun this
282-file baseline after that slice; files leaving `csharp_not_supported` will
immediately enter strict node, table, symbol, declaration, and diagnostic
comparison. Keep the timeout, crash, protocol, and failure classifications in
place as coverage expands.
