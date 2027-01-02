# Per-node module-check corpus differential

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).

This directory compares the existing C# module-checking methods with the real
Go upstream methods on the locked Vue and Hono Programs. It observes every
import/export declaration node separately and records matched diagnostics,
diagnostic mismatches, explicit unsupported branches, and unexpected errors.
It is a module-declaration differential slice, not a complete Program check.

## Construction and call path

One invocation measures the fixed Vue and Hono inputs once each in that order.
For each corpus, the C# probe reuses the existing check-corpus construction
path: `ProgramGraphLoader.LoadFromConfigFile` with `OsVfs.FS()`, a real
`TypeScriptCS.Checker.Program`, `Program.BindSourceFiles()`, and
`Program.GetTypeChecker()` including global merge and augmentation. The Go
probe uses the real `tsoptions.GetParsedCommandLineOfConfigFile`,
`compiler.NewProgram` (single-threaded), and `checker.NewChecker`.

Both probes traverse all loaded Program files in Program order, then each
file's top-level statements in `ForEachChild` preorder. They record every
`ImportDeclaration`, `JSImportDeclaration`, `ExportDeclaration`, and
`ExportAssignment`. The `JSImportDeclaration` kind is included because the
shared upstream and C# module-check entry handles both import-declaration
kind variants; neither locked corpus currently contains one.

For every node the probes:

1. replace only the checker's diagnostic collection with an empty collection;
2. call the existing declaration-specific method (`CheckImportDeclaration` /
   `checkImportDeclaration`, `CheckExportDeclaration` /
   `checkExportDeclaration`, or `CheckExportAssignment` /
   `checkExportAssignment`);
3. collect only the diagnostics produced by that call;
4. continue with the next node even when the C# method throws.

The initialized Checker and its caches remain shared within a corpus, matching
the real checker construction and call sequence. No declaration, symbol, or
diagnostic is fabricated and no failing node is skipped or counted as matched.
Go calls the unexported real methods through a temporary `-overlay` entry in
the read-only upstream `internal/checker` package; the upstream directory is
never modified.

## Compared fields and outcomes

The C# and Go reports use half-open internal UTF-8 byte offsets and compare each
node's full ordered diagnostic array: file, pos, end, len, code, category,
source, message key, message arguments, message chain, related information,
reports-unnecessary, reports-deprecated, and skipped-on-no-emit. Paths under
the project root become `<ROOT>/...`, bundled libraries retain
`bundled:///libs/...`, and other absolute paths become
`<EXTERNAL#hash>/basename` so reports contain no host user paths.

The comparison assigns one outcome to every node:

- `matched`: both real methods returned and the complete diagnostic arrays are
  equal;
- `mismatch`: both real methods returned but any diagnostic field or array
  length differs;
- `unsupported`: the C# method threw `NotSupportedException`;
- `unexpected_error`: any other exception or a Go panic.

`firstBlocker` is the first non-`matched` node in traversal order.
`firstUnsupported` and `firstMismatch` identify those outcomes separately.
`blockers` groups failures by outcome, classification, source location, and
difference signature, retaining a sample node for follow-up work. A run exits
successfully when the measurement and comparison are structurally valid even
when nodes are mismatched or unsupported; the report always sets
`programComplete` to `false`.

## Components

- `run-module-check.ps1`: validates the existing graph/project corpus lock,
  builds the tools offline, runs each probe once, and invokes the comparator.
- `go-probe/main.go`: real Go Program/Checker observation runner.
- `oracle_hook.go`: temporary overlay wrapper that resets diagnostics and
  invokes the exact upstream unexported check methods.
- `ModuleCheckCorpusProbe/`: Release C# probe with unique assembly name
  `ModuleCheckCorpusProbe`; the only Core change is the matching
  `InternalsVisibleTo` declaration in
  `Checker/ModuleChecking/CorpusFriend.cs`.
- `diff-module-check/main.go`: schema, node identity, diagnostic field, outcome,
  and first-blocker comparator.
- `baseline.json`: generated compact result summary committed for review.
- `BASELINE.md`: measured result and next blockers.

Default full reports, binaries, and overlays stay in ignored `artifacts/`,
`bin/`, `.scratch/`, `bin/`, and `obj/` directories.

## Reproduce

Supply the locked corpus roots explicitly or through the existing
`TSCS_CHECK_CORPUS_VUE_ROOT` / `TSCS_CHECK_CORPUS_HONO_ROOT` (or graph-corpus)
environment variables. The following placeholders contain no machine-specific
paths:

~~~powershell
pwsh eng/oracle/module-check/run-module-check.ps1 -BuildOnly `
  -VueRoot '<vue-root>' -HonoRoot '<hono-root>' `
  -Upstream .reference/TypeScript/tsc/internal

pwsh eng/oracle/module-check/run-module-check.ps1 -SkipBuild `
  -VueRoot '<vue-root>' -HonoRoot '<hono-root>' `
  -Upstream .reference/TypeScript/tsc/internal

pwsh eng/oracle/module-check/run-module-check.ps1 -SkipBuild `
  -VueRoot '<vue-root>' -HonoRoot '<hono-root>' `
  -SummaryOut eng/oracle/module-check/baseline.json
~~~

The builder forces `GOWORK=off`, `GOPROXY=off`, `GOSUMDB=off`, and an installed
Go 1.27 toolchain. It uses a generated read-only modfile pointing at the
explicit upstream checkout and verifies that `internal/compiler` and
`internal/checker` resolve inside it. The C# Release build uses
`dotnet -m:1 -nr:false` against the real Core project.

Runtime outputs are:

- `artifacts/reports/module-check-go-report.json`;
- `artifacts/reports/module-check-csharp-report.json`;
- `artifacts/reports/module-check-comparison-report.json`, including every
  compared node and both diagnostic arrays;
- the compact summary, copied to `baseline.json` when requested.

## Limits

The harness checks only module-declaration entry methods. It does not execute
the complete source-element traversal, non-module statement checking,
full-program semantic diagnostics, emit, or incremental behavior. A matched
node proves agreement only for that isolated call on the shared initialized
Checker; the overall corpus remains incomplete whenever any mismatch or
unsupported node exists. See `BASELINE.md` for the measured first blockers.
