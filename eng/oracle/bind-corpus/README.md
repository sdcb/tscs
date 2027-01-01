# Binder corpus differential harness

This directory compares complete Binder snapshots from the locked Go
TypeScript v7.1.2 `binder.BindSourceFile` entry with the real mainline C#
`TypeScriptCS.Binder.Binder.BindSourceFile` entry over source files. Both probes
first parse with their real mainline parser and then invoke binding; neither
probe supplies a fallback snapshot or fabricates missing binding work.

The Go probe imports the read-only upstream packages directly. The C# probe is
a `net11.0` executable named `BindCorpusProbe` with a `ProjectReference` to
`src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`. Access to internal binder and
AST types is granted only by `src/TypeScriptCS.Core/Binder/BindCorpusVerification.cs`
with `[assembly: InternalsVisibleTo("BindCorpusProbe")]`.

## Components

- `go-probe/main.go`: persistent real-file probe calling upstream
  `parser.ParseSourceFile`, `binder.BindSourceFile`, and `Node.ForEachChild`.
- `BindCorpusProbe/Program.cs`: persistent real-file probe calling mainline
  `Parser.ParseSourceFile` and `Binder.BindSourceFile`.
- `diff-binder/`: per-file coordinator, snapshot graph validator, comparator,
  failure classifier, JSON Lines report writer, and aggregate summary writer.
- `run-bind-corpus.ps1`: lock-checked Release builder and runner using the
  shared `eng/oracle/parse-corpus` manifests and manifest verifier.
- `BASELINE.md`: reproducible strict 282-file baseline, coverage audit,
  single-file controls, and the current comparison boundary.

All source and documentation comments are in English. Modified files carry an
Apache-2.0 modifications notice. Build outputs and reports remain under ignored
`bin/`, `obj/`, and `.scratch/` directories.

## Locked corpus reuse

The runner reuses `eng/oracle/parse-corpus/locked-corpus/vue.sha256` (125 files)
and `hono.sha256` (157 files) without copying either manifest. Before a locked
run it invokes the existing `eng/oracle/parse-corpus/verify-locked-corpus.ps1`.
The coordinator also validates every manifest entry, relative path, SHA256
digest, and file before starting either probe.

No corpus files or machine-specific paths are stored in the repository.
Configure roots with explicit arguments or reuse the parse-corpus environment
variables:

```powershell
$env:TSCS_PARSE_CORPUS_VUE_ROOT = '<vue-root>'
$env:TSCS_PARSE_CORPUS_HONO_ROOT = '<hono-root>'
```

For the fixed manifests, point the roots at a checked working copy of the
corresponding corpus tree. `node_modules` and unrelated host files are never
walked because only paths listed in the locked manifest are dispatched.

## Build and run

The default upstream resolution uses the sibling `../upstream/tsc` checkout
when present and otherwise falls back to `.reference/TypeScript/tsc`. Either
the checkout root or its `internal` directory is accepted. The examples below
pass the portable reference internal path explicitly.

Run the complete locked Vue and Hono comparison in Release mode:

```powershell
pwsh ./eng/oracle/bind-corpus/run-bind-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -Report .scratch/bind-corpus/compare-282.jsonl `
  -JsonSummary .scratch/bind-corpus/compare-282-summary.json `
  -MaxFailures 20 -MaxFieldDiffs 20 -ProgressEvery 50
```

Run a single file without requiring configured corpus roots:

```powershell
pwsh ./eng/oracle/bind-corpus/run-bind-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -File <source-file> `
  -Report .scratch/bind-corpus/file.jsonl `
  -JsonSummary .scratch/bind-corpus/file-summary.json
```

`-SkipBuild` reuses existing probe binaries under `bin/` and the C# probe
Release output directory. On a clean checkout, omit it. The build step verifies
the scoped upstream lock, resolves the Go 1.27+ toolchain with
`GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`, generates a read-only module
file under `.scratch/`, checks that Go resolves `internal/binder` from the
explicit upstream checkout, and builds the Go tools with the resolved Go 1.27+
toolchain. The C#
probe builds with `-c Release -m:1 -nr:false --disable-build-servers`.

## Probe protocol and compared snapshot

Each request is one UTF-8 line `<id>\t<base64-utf8-path>`. Each response is one
JSON line carrying `schemaVersion` (currently `3`), `id`, and `ok`. The
coordinator rejects unknown fields, trailing JSON, a schema-version mismatch,
missing required arrays, `isBound=false`, or a snapshot that fails graph
validation as an explicit protocol failure. Failed responses carry `stage`,
`errorKind`, `errorType`, and `message`.

The snapshot preserves the identity of every discovered AST node by preorder
ordinal. Nodes referenced outside the AST preorder receive deterministic IDs in
`externalNodes`; every node descriptor carries both a stable `nodeId` and, for
collected nodes, `nodeOrdinal`. Node records compare depth, child index,
kind/name, UTF-8 `pos`/`end`, flags, declaration/exportable/locals slot
presence, source symbol link, local symbol link, locals table link, next
container link plus full descriptor, and the `FlowNode`, `EndFlowNode`,
`ReturnFlowNode`, and `FallthroughFlowNode` slots.

Module state compares `externalModuleIndicator`, `commonJSModuleIndicator`,
module augmentation descriptors and text, pattern ambient module text, UTF-8
star offset and symbol, source-level symbol/locals links, and `globalExports`.

Symbol tables compare identity, owner kind/ordinal/symbol, global-exports flag,
entry order, entry key, and entry symbol link. They also compare complete
inverse owner lists: `nodeOwners`, `memberOwners`, and `exportOwners`, so a
locals or module-exports reference is checked from both sides. Graph
validation requires these inverse lists to be canonical and every table to be
reachable. Symbols compare IDs, flags, check flags, names, declaration list
presence/count/order/descriptors, value declaration, parent, members/exports
tables, and export symbol links. Validation also requires a node symbol to
list that node in its declarations, a value declaration to be in its symbol's
declarations, and a local symbol's `exportSymbol` to equal the node's symbol.

Flow records compare identity, 32-bit flags, associated node descriptor,
single antecedent, ordered antecedent list, switch-clause statement/start/end,
and reduce-label target/antecedents. Synthetic switch-clause and reduce-label
nodes are preserved through the external-node identity table.

Bind diagnostics compare count and order, code, UTF-8 range, category, source,
message key, rendered message, `messageText`, file node descriptor,
`reportsUnnecessary`, `reportsDeprecated`, `skippedOnNoEmit`, repopulation
info (`kind`, `moduleReference`, `mode`, `packageName`), message arguments,
message chains, and related information recursively. Dynamic private-identifier
runtime suffixes are normalized to first-occurrence stable IDs in both probes
so the comparison remains deterministic across process restarts.

## Known comparison boundary

The snapshot and coordinator validate the published single-file Binder graph,
while deliberately leaving these items outside this comparison:

- `FlowList` cell sharing and linked-list cell identity; only the ordered flow
  IDs in each antecedent list are compared.
- Parser-owned AST detail such as `Node.Parent`, source text, imports, ambient
  module name strings, pragmas, and parse diagnostics, which belong to the
  separate parser corpus harness.
- `SymbolData` alias sharing and cached checker symbol IDs; Binder does not
  share symbol data or assign checker IDs, and checker state is out of scope.
- Transient Binder instance state after `BindSourceFile` returns, which is not
  published on the source file or its symbols and nodes.
- Cross-file/program symbol merging and module resolution; this harness invokes
  single-file `BindSourceFile` only.
- Exhaustive script-kind coverage. The locked manifest contains 282 `.ts`
  files; supplemental single-file probes exercise `.js` CommonJS and `.tsx`
  JSX, while `.jsx`, `.mjs`, `.cjs`, `.mts`, `.cts`, `.d.ts`, and JSON are not
  exhaustively covered by the locked baseline.

## Outcomes and classifications

Every manifest file produces one JSON Lines report record, including passing
files, mismatches, and probe failures. `status` is `pass`, `mismatch`, or
`probe_failure`. Each probe summary records `ok`, `error`, `timeout`, `crash`,
`protocol`, or `start_failed`, along with the precise error class, stage, type,
and message when available.

Mismatch records retain the first difference, up to `--max-field-diffs`
additional differences, all distinct `failureClasses`, and a truncation flag.
Classes separate top-level metadata, node structure/kind/range/flags/slots and
links, table ownership/entries, symbol identity/flags/names/declarations/parent
and table links, module indicators/augmentations/pattern modules, flow slots and
flow-graph payloads, and diagnostic fields/chains. Aggregate `mismatchFields`
and `failureClasses` counts include differences beyond the retained per-file
cap.

Probe crashes, timeouts, malformed responses, start failures, unsupported
binding paths, and ordinary exceptions are isolated per file. The affected
probe is terminated and restarted for later files; the batch continues. The
JSON summary separately counts passed, mismatched, and probe-failure files as
well as timeouts, crashes, protocol failures, and probe errors.

`--dump-dir <path>` optionally writes each full Go and C# probe response as an
indented JSON file. `--show-passes` prints one line per passing file, and
`--fail-fast` stops after the first failing file.

The coordinator exits `0` only when every dispatched file passes, `1` when at
least one mismatch or probe failure is recorded, and `2` for invalid arguments,
manifest/hash errors, or output I/O errors.
