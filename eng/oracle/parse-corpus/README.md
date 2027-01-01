# Parser corpus differential harness

This directory compares complete parse trees and diagnostics from the locked Go
TypeScript v7.1.2 parser with the real mainline C# `Parser.ParseSourceFile`
entry over source files. The Go probe imports the read-only upstream packages
directly. The C# probe is a `net11.0` executable with a `ProjectReference` to
`src/TypeScriptCS.Core/TypeScriptCS.Core.csproj` and uses the single
`InternalsVisibleTo("ParseCorpusProbe")` declaration in
`src/TypeScriptCS.Core/Parser/ParseCorpusAssemblyInfo.cs`.

The harness never supplies a substitute parser or fills in missing parser
slices. When the mainline entry rejects a file, the observed exception is
recorded as an explicit failure classification and the batch continues.

## Components

- `go-probe/main.go`: persistent real-file probe calling upstream
  `internal/parser.ParseSourceFile` and walking `Node.ForEachChild` in order.
- `ParseCorpusProbe/Program.cs`: persistent real-file probe calling the real
  `TypeScriptCS.Parser.Parser.ParseSourceFile` entry with its default
  dependencies.
- `diff-parser/main.go`: per-file coordinator, comparator, failure classifier,
  report writer, and aggregate summary writer.
- `run-parse-corpus.ps1`: lock-checked builder and runner following the
  existing `eng/oracle/corpus` workflow and `dotnet -m:1 -nr:false` settings.
- `locked-roots.json`: labels and repository-relative paths for the locked
  `vue` and `hono` corpus roots.
- `BASELINE.md`: reproducible baseline results and the current real gap.

All source and documentation comments are in English. Modified files carry an
Apache-2.0 modifications notice.

## Corpus selection

With no `-File`, `-Root`, `-VueRoot`, or `-HonoRoot` argument, the wrapper uses
the locked `vue` and `hono` roots from `locked-roots.json` and passes their
labels to the coordinator. The paths are resolved relative to the repository
root, so no machine-specific path is embedded in the repository.

`-File` selects single-file mode when no root argument is supplied: the locked
roots are not walked, the extension filter is not applied, and each explicit
file is sent to the probes as given. Passing `-Root`, `-VueRoot`, or `-HonoRoot`
replaces the default locked-root selection; `-File` may be combined with those
explicit roots. `-VueRoot` and `-HonoRoot` keep the labels `vue` and `hono` in
reports.

While walking a root, the default extension set is `ts,tsx,mts,cts` and can be
changed with `-Extensions`. `node_modules` and `.git` are always skipped, and
additional directory names may be supplied with `-ExcludeDir`. Files with a
diagnostic, a known parser gap, or a mismatch are never filtered out. Only
directory and extension discovery selects corpus inputs; every discovered file
is dispatched and recorded.

## Build and run

The default upstream resolution uses the sibling `../upstream/tsc` when it
exists and otherwise falls back to `.reference/TypeScript/tsc`. Portability
examples below pass the reference checkout explicitly:

```powershell
pwsh ./eng/oracle/parse-corpus/run-parse-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc
```

Build and run only the Go real-parser baseline:

```powershell
pwsh ./eng/oracle/parse-corpus/run-parse-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc `
  -GoOnly `
  -Report .scratch/parse-corpus/go.jsonl `
  -JsonSummary .scratch/parse-corpus/go-summary.json
```

Run one file through both real parsers and retain full per-file probe
responses:

```powershell
pwsh ./eng/oracle/parse-corpus/run-parse-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc `
  -File <source-file> `
  -Report .scratch/parse-corpus/file.jsonl `
  -JsonSummary .scratch/parse-corpus/file-summary.json `
  -DumpDir .scratch/parse-corpus/dump
```

Run the default locked Vue and Hono roots in comparison mode:

```powershell
pwsh ./eng/oracle/parse-corpus/run-parse-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc `
  -Report .scratch/parse-corpus/compare.jsonl `
  -JsonSummary .scratch/parse-corpus/compare-summary.json `
  -ProgressEvery 200
```

The build step verifies the scoped upstream lock, forces `GOWORK=off`,
`GOPROXY=off`, `GOSUMDB=off`, and builds both Go packages against the explicit
upstream path through a generated read-only `-modfile`. The C# probe is built
in Release against the real Core project. Build outputs and reports stay under
ignored `bin/`, `obj/`, and `.scratch/` paths.

## Probe protocol and compared fields

Each request is one UTF-8 line `<id>\t<base64-utf8-path>`. Each successful
response is one JSON line with this shape:

```json
{
  "id": 1,
  "ok": true,
  "scriptKind": 3,
  "nodes": [
    {
      "depth": 0,
      "childIndex": 0,
      "kind": 307,
      "kindName": "KindSourceFile",
      "pos": 0,
      "end": 42,
      "flags": 0
    }
  ],
  "diagnostics": [],
  "jsDiagnostics": [],
  "jsdocDiagnostics": []
}
```

Nodes are emitted in `ForEachChild` preorder, starting at `SourceFile` and
including the end-of-file token. `depth` and `childIndex` preserve the exact
parent/child structure and child order. `pos` and `end` are parser byte offsets
into the UTF-8 source representation. The coordinator compares every node and
all of the following fields:

- `scriptKind` and total node count;
- per-node `depth`, `childIndex`, numeric `kind`, `kindName`, `pos`, `end`, and
  `flags`;
- `diagnostics`, `jsDiagnostics`, and `jsdocDiagnostics` array lengths and,
  in array order, `code`, `pos`, `end`, `category`, `source`, `messageKey`, and
  localized `message`.

`-DumpDir` writes the complete response for each probe and file, so every
traversed node and diagnostic can be inspected without truncation. Probe error
responses use `ok:false`, `errorKind`, `errorType`, and `message`.

## Outcomes and failure isolation

Every processed file gets one JSON Lines report record with status `pass`,
`mismatch`, `probe_failure`, `go_ok`, or `go_failure`. `failureClasses` contains
unique per-file classes. Mismatch classes include `ast_script_kind`,
`ast_structure`, `ast_kind`, `ast_kind_name`, `ast_range`, `ast_flags`,
`diagnostic_count`, and diagnostic leaf classes. Probe classes include
`csharp_not_supported`, `csharp_exception`, `csharp_io`, `go_panic`,
`go_crash`, `csharp_crash`, `go_timeout`, `csharp_timeout`, `go_protocol`,
`csharp_protocol`, and `go_unsupported_script_kind` or its C# equivalent.

The coordinator keeps one persistent process per probe. If a probe times out,
crashes, or violates the JSON protocol, that failure is attached to the current
file, the affected probe is terminated and restarted, and processing continues
with the next file. An exception caught inside a probe returns a structured
error response without terminating that probe. `-FailFast` is the only option
that stops a batch early.

Broken-down output controls:

- `-MaxFiles N`: cap processed files; `0` is unlimited.
- `-MaxFailures N`: print at most `N` failing file summaries; `0` suppresses
  details and `-1` prints all. All files are still processed and counted.
- `-MaxFieldDiffs N`: retain at most `N` differences per file; `0` keeps only
  the first difference, and `-1` retains all.
- `-ProgressEvery N`: stderr progress interval; `0` disables progress.
- `-TimeoutSeconds N`: timeout for one complete probe response per file.
- `-ShowPasses`: print one line per successful file.
- `-SkipBuild`: reuse executables already built under `bin/` and
  `ParseCorpusProbe/bin/Release/net11.0/`.

Exit codes are `0` when every file passes (or every file succeeds in Go-only
mode), `1` when there is any mismatch or probe failure, and `2` for invalid
configuration, build failure, initial probe startup failure, or report I/O
failure.

## Limits

The mainline C# entry accepts `string`, while the Go entry accepts raw bytes.
The C# probe decodes file bytes with the mainline Go-compatible UTF-8 decoder
before calling the parser; byte-exact parity for invalid UTF-8 inputs remains
dependent on the mainline parser accepting the raw byte representation.

The harness uses no reflection, no dynamic code generation, no alternate
parser, and no automatic success filtering.
