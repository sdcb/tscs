# Locked program-graph corpus differential

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(715a8bf8d11b6ffac48be74167ea8caefa09e7a7).

This harness compares the real C# ProgramGraphLoader with the read-only Go
compiler.NewProgram over the locked Vue and Hono work trees. Both probes call
their production project loader, filesystem, bundled-library wrapper, module
resolver, and source parser. No directory scan substitutes for either loader.

## Components

- GraphCorpusProbe/: C# net11.0 executable with the unique assembly name
  GraphCorpusProbe and the exact internal access declared in
  Core/Compiler/Graph/AssemblyInfo.cs.
- go-probe/main.go: upstream Go probe using tsoptions, compiler.NewProgram,
  bundled.WrapFS, osvfs.FS(), and the real single-threaded program loader.
- diff-graph/main.go: ordered JSON coordinator, field-level difference reporter,
  snapshot writer, and summary writer.
- run-graph-corpus.ps1: offline builder and runner using Release builds,
  dotnet -m:1 -nr:false, a verified Go 1.27+ toolchain, and scratch files below
  this directory.
- verify-locked-corpus.ps1: lock validator delegating to the project-corpus
  verifier, which in turn validates the sibling parse-corpus source manifests.

The graph lock uses the existing portable inputs without copying them:

- ../parse-corpus/locked-corpus/vue.sha256 and hono.sha256 pin every included
  TypeScript source file and canonical tree digest.
- ../project-corpus/locked-corpus/project-lock.json pins both tsconfig.json
  hashes and references those source manifests.

## Compared snapshot

Each probe emits one JSON snapshot with identical key order:

- top-level label, ok/error state, config diagnostics, fileCount, ordered files,
  ordered module resolutions, and ordered type-reference resolutions;
- each file includes normalized fileName and PathKey, scriptKind,
  isDeclaration, isLib, and the exact diagnostics, jsDiagnostics, and
  jsdocDiagnostics arrays in order;
- each module resolution includes containing file, module name and mode,
  resolved file and path, extension, external-library flag, and package id;
- each type resolution includes containing file, directive name and mode,
  resolved file/path/original path, package id, external-library flag, and
  primary flag;
- each diagnostic includes code, UTF-8 byte pos/end, category, source, message
  key, and English message.

All rooted paths are converted to POSIX <ROOT>/... form; bundled libraries keep
their bundled:///libs/... identity. Arrays preserve production loader order.
Objects are compared in key order as well as value order.

## Reproduce

No machine-specific path is stored in the repository. Supply the locked roots or
set TSCS_GRAPH_CORPUS_VUE_ROOT and TSCS_GRAPH_CORPUS_HONO_ROOT:

    pwsh eng/oracle/graph-corpus/verify-locked-corpus.ps1 -Corpus all -VueRoot '<vue-work-root>' -HonoRoot '<hono-work-root>'

    pwsh eng/oracle/graph-corpus/run-graph-corpus.ps1 -VueRoot '<vue-work-root>' -HonoRoot '<hono-work-root>' -Upstream .reference/TypeScript/tsc/internal

Reports are written to the ignored artifacts/reports directory by default.
Use -ReportDir, -MaxDiffs, -TimeoutSeconds, -SkipBuild, or -SkipManifestCheck
for exploratory runs. The wrapper forces GOWORK=off, GOPROXY=off, GOSUMDB=off,
and a generated read-only modfile resolving internal/compiler to the explicit
upstream checkout. It never modifies the upstream tree.

The harness records explicit probe failures with ok=false and errorKind instead
of manufacturing a passing snapshot. See BASELINE.md for the observed locked
corpus results and the first repaired gap.

## Optional full-program binding differential

Pass -Bind to run an explicit second phase after the unchanged strict graph
comparison succeeds:

    pwsh eng/oracle/graph-corpus/run-graph-corpus.ps1 -Bind -VueRoot '<vue-work-root>' -HonoRoot '<hono-work-root>' -Upstream .reference/TypeScript/tsc/internal

Without -Bind, the runner performs only the original graph snapshot comparison
and exits with the graph coordinator status. With -Bind, the runner:

- reads the exact ordered file list from the successful Go Program graph
  snapshot and verifies it against the C# graph snapshot;
- maps <ROOT>/... entries to the locked project trees (including resolved
  external package declarations) and bundled:///libs/... entries to the
  read-only upstream bundled library files;
- hashes every mapped file into two exact SHA256 manifests per corpus, one for
  project/external files and one for bundled standard-library files;
- builds the existing eng/oracle/bind-corpus Go probe, C# probe, and
  diff-binder coordinator from their unchanged sources, redirecting all build
  output into eng/oracle/graph-corpus/bin and .scratch;
- runs the reused bind-corpus coordinator over every manifest entry and writes
  per-file JSON Lines results plus aggregate summaries.

Each binding outcome compares binding success, per-file symbol counts, global
exports, every node binding slot/link, all local/module/member/export symbol
tables in entry order, symbol flags/names/declarations/parents/table links, and
bind diagnostics including arguments, chains, and related information. The
runner requires one outcome for every graph file and rejects missing or
duplicate outcomes, so no file is skipped.

Outputs in the report directory:

- <label>.bind.jsonl: one full bind-corpus outcome per file;
- <label>.bind-coordinator-summary.json: the reused coordinator summary;
- <label>.bind-summary.json: graph-corpus classification with exact counts and
  grouped production gaps;
- bind-summary.json: combined result for all selected corpora.

An exact match is status pass. A C# NotSupportedException reported by the real
binder probe at stage bind is recorded as an explicit production gap with its
class, error type, message, and count; it is never reported as a pass or
omitted. Go failures, transport failures (timeout, crash, protocol), mismatches,
and other C# exceptions are unexpected failures and make the optional mode exit
nonzero. With zero unexpected failures, the mode returns zero even when
explicit gaps are recorded, while preserving the gap counts in the summary.

The reused bind-corpus probe parses and binds each selected physical file
through the real parser and BindSourceFile entry. The file set and contents come
from the actual Go/C# Program graph snapshots; checker state, cross-file
type-checking, and emit remain outside this mode.
