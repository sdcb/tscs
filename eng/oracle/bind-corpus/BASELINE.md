# Binder corpus strict baseline

Measured on 2027-01-02 against:

- Go upstream: microsoft/TypeScript v7.1.2 commit
  `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.
- Current worktree at `1f0c265`, which includes mainline assignment and
  CommonJS binder work through `40bdf8d` and subsequent mainline merges.
- Snapshot/probe schema version `3` with strict response decoding and snapshot
  graph validation.
- Locked manifests reused from `eng/oracle/parse-corpus/locked-corpus`:
  `vue` with 125 files and `hono` with 157 files (282 total). Every manifest
  file is dispatched to both real `BindSourceFile` entries; failures are not
  filtered.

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

| Group | Files | Passed | Mismatched | Probe failures | Timeouts | Crashes | Protocol failures | Probe errors |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `vue` | 125 | 125 | 0 | 0 | 0 | 0 | 0 | 0 |
| `hono` | 157 | 157 | 0 | 0 | 0 | 0 | 0 | 0 |
| Total | 282 | 282 | 0 | 0 | 0 | 0 | 0 | 0 |

Both probes succeeded on all 282 files. There are no remaining differences in
the fields covered by schema version 3; both probes also reported `isBound=true`
for every file.

| Compared quantity | `vue` | `hono` | Total |
| --- | ---: | ---: | ---: |
| Source symbol counts | 16,242 | 14,073 | 30,315 |
| AST node bindings | 138,726 | 116,608 | 255,334 |
| Symbol tables | 3,720 | 3,754 | 7,474 |
| Symbol records | 16,242 | 14,073 | 30,315 |
| External/synthetic node identities | 192 | 43 | 235 |
| Flow records | 21,389 | 12,067 | 33,456 |
| Node flow slots | 81,039 | 58,605 | 139,644 |
| Module augmentations | 1 | 6 | 7 |
| Pattern ambient modules | 1 | 0 | 1 |
| Bind diagnostics | 0 | 0 | 0 |

Every passing file matched on node symbol/local-symbol/locals/next-container
links, canonical bidirectional table ownership, module indicators and exports,
symbol declarations/value declarations/parents/export links, flow slots and
flow-graph payloads, and every compared diagnostic field.

## Snapshot hardening and false-positive audit

The previous snapshot could not observe several Binder outputs. Schema 3 adds
them and makes malformed snapshots fail instead of passing:

- Responses carry an exact `schemaVersion`; the coordinator rejects unknown
  fields, trailing JSON, version mismatches, missing required arrays, and
  `isBound=false`.
- `SourceFile` adds `externalModuleIndicator`, `commonJSModuleIndicator`, module
  augmentation descriptors/text, pattern ambient module text/UTF-8 star offset/
  symbol, source-level symbol/locals links, and the global-exports flag.
- Nodes and referenced nodes carry stable integer identities. Nodes outside the
  AST preorder are recorded in `externalNodes`, so synthetic flow nodes or
  external declarations cannot collapse to equal `null` ordinals.
- Tables record all inverse owners (`nodeOwners`, `memberOwners`,
  `exportOwners`) rather than only the first owner. The validator recomputes
  those lists, requires canonical reachability, and rejects dangling or
  mismatched owner links.
- Validation requires every node symbol to list the node in its declarations,
  every value declaration to appear in its symbol's declarations, and every
  local symbol's `exportSymbol` to equal the node's declared symbol.
- Flow-node records compare flags, associated node, single antecedent, ordered
  antecedent list, switch-clause data, and reduce-label data. All four node flow
  slots are compared with slot-presence flags.
- Diagnostics add file identity, `messageText`, `reportsUnnecessary`,
  `reportsDeprecated`, `skippedOnNoEmit`, and repopulation metadata alongside
  code, UTF-8 range, category, source, message key, rendered message, arguments,
  chains, and related information.

The validator rejects broken graphs as `go_protocol` or `csharp_protocol`; such
results cannot be counted as passes. Focused Go unit tests verify exact mismatch
classes for all new field groups and reject dangling symbols, noncanonical table
owners, broken local/export links, mismatched descriptors, and invalid flow
links.

## Single-file synthetic controls

All controls used ignored `.scratch` files and never modified the locked Vue or
Hono inputs.

Positive controls against both real probes:

- Duplicate block-scoped declarations produced two matching bind diagnostics;
  multiple `export default` declarations produced two TS2528 diagnostics with
  one matching `relatedInformation` entry each.
- A standalone `declare module "pkg/*"` produced one matching pattern ambient
  module record with UTF-8 `starIndex=4`.
- A module/augmentation/namespace/diagnostic fixture produced 63 nodes, 11
  tables, 19 symbols, 8 flows, 38 flow slots, 2 module augmentations, and 2
  bind diagnostics, all matching.
- A CommonJS `.js` control produced 28 nodes, 3 tables, 8 symbols, 4 flows, 20
  flow slots, and a non-null CommonJS module indicator, all matching.
- A TSX `.tsx` control produced 31 nodes, 5 tables, 9 symbols, 2 flows, and 15
  flow slots, all matching.

Negative controls used an ignored response proxy that altered exactly one field
of the C# response for one synthetic source file while preserving a valid graph.
Each run exited `1` with `status=mismatch` and the expected class:

| Mutated observation | First mismatch class |
| --- | --- |
| Flow flags | `flow_flags` |
| Diagnostic flag | `diagnostic_flags` |
| Module augmentation text | `module_augmentation` |
| Module exports table entry key | `table_entry` |
| Symbol name | `symbol_name` |
| Swapped node locals links plus canonical inverse owners | `node_locals_link` |
| Pattern ambient module star index | `pattern_ambient_module` |

## Remaining comparison boundary

No remaining difference is known within the schema-3 fields on the locked 282
files. The following are intentionally not claimed as covered by this baseline:

- `FlowList` cell identity and shared-tail identity; only flattened ordered
  antecedent flow IDs are compared.
- Parser-owned AST/source detail such as `Node.Parent`, source text, imports,
  ambient-module name strings, pragmas, and parse diagnostics; those belong to
  the separate parser corpus.
- `SymbolData` sharing identity and cached checker symbol IDs. Binder does not
  share symbol data or assign checker IDs; those are checker/lazy state.
- Transient Binder instance state after `BindSourceFile` returns, including
  active labels, current flow, and expando work lists that are not published on
  the returned source graph.
- Cross-file/program symbol merging, module resolution, and checker state; this
  harness invokes single-file `BindSourceFile` only.
- Exhaustive script-kind coverage. All 282 locked files are `.ts`; supplemental
  controls cover `.js` CommonJS and `.tsx` JSX, but `.jsx`, `.mjs`, `.cjs`,
  `.mts`, `.cts`, `.d.ts`, and JSON are not exhaustively covered.
- Naturally populated diagnostic edge values. The locked corpus has zero bind
  diagnostics; supplemental controls exercise actual redeclaration and related
  information diagnostics, while non-empty message chains, repopulation info,
  and diagnostic flags are exercised by comparator unit tests and are not
  observed as populated by current Binder outputs in this corpus.

Future Binder changes should keep this schema-3 run as a strict gate. If Binder
later publishes shared flow-list/symbol-data identity or produces richer
diagnostic payloads, extend the snapshot with explicit identity records rather
than relying on flattened values.
