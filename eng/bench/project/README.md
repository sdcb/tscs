# Project graph load and full-graph bind benchmark

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This directory contains a reproducible end-to-end benchmark for the real Go
TypeScript v7.1.2 project-loading and binding stages and the corresponding real
TypeScriptCS mainline stages. It measures only:

1. Project graph loading: Go `tsoptions.GetParsedCommandLineOfConfigFile`
   followed by `compiler.NewProgram` with `SingleThreaded=true`; C#
   `ProgramGraphLoader.LoadFromConfigFile` over `OsVfs.FS()`.
2. Full-graph binding: Go `Program.BindSourceFiles()` and C#
   `Checker.Program.BindSourceFiles()` in processed-file order.

The C# loading type is named `ProgramGraph` in this repository; it corresponds
to the project graph stage loaded by Go `compiler.NewProgram`. Type checking,
semantic diagnostics, emit, incremental updates, and full compilation are
outside this benchmark. Results must not be described as full-compiler timings.

## Locked inputs

The runner reuses the existing graph-corpus lock instead of copying or
rewriting corpus manifests. Before building or loading anything it invokes
`eng/oracle/graph-corpus/verify-locked-corpus.ps1`, which delegates to the
project-corpus and parse-corpus validators. Those locks pin:

- Vue: 125 locked project TypeScript files and its `tsconfig.json` SHA-256.
- Hono: 157 locked project TypeScript files and its `tsconfig.json` SHA-256.
- Upstream identity: `microsoft/TypeScript` v7.1.2 commit
  `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

Roots must contain no extra or modified TypeScript source files, because the
graph-corpus validator rejects extras. Configure them with `-VueRoot` and
`-HonoRoot` or with the existing `TSCS_GRAPH_CORPUS_VUE_ROOT` and
`TSCS_GRAPH_CORPUS_HONO_ROOT` environment variables.

The bind-corpus boundary is also reused: the benchmark does not bind a hand
selected source subset. It binds every file returned by each real loader in
load order, including resolved `node_modules` declarations and bundled standard
libraries. Every loaded file's UTF-8 source content is SHA-256 hashed before
timing. `node_modules` is intentionally outside the portable project lock, so
its resolved file identities and content digests are checked through the
workload equivalence gate described below.

## Workload equivalence gate

Before any timing is allowed, separate Go and C# `verify` processes load and
bind each locked corpus with the real APIs. Both emit the same canonical
workload fields:

- ordered normalized file identities, path keys, script kinds, declaration and
  library flags, and SHA-256 digests of every loaded source text;
- physical versus bundled file counts and reachable final-AST node, text, and
  identifier counts;
- parser and configuration diagnostic counts and values, plus the ordered
  resolved module and type-reference tables;
- bound file count, symbol counts, bind diagnostics, and an ordered per-file
  binding fingerprint;
- a combined graph digest, bind digest, and workload digest.

The runner requires exact Go/C# equality for every shared workload field, the
normalized physical file list, and all digests. Otherwise it fails before any
measurement process starts. It also requires every one of the 125 Vue and 157
Hono manifest source paths to appear in the verified loaded physical file list,
so a partial graph cannot pass as a full-corpus measurement. The raw
parser-factory node counter is retained as the runtime-specific
`parserFactoryNodeCount` diagnostic because speculative parsing can create
transient nodes that are discarded before the final tree. It is not part of
workload equivalence; the reachable final-AST count and the ordered per-file
binding digest are.

Each measurement process repeats the gate independently. An untimed full
load-and-bind preflight is fingerprinted and must exactly match the expected
workload JSON before any warmup or measured timing begins. The measured pass is
fingerprinted again after timing and must still match.

## Measurement protocol

Each runtime, corpus, and sample runs in a fresh isolated process. The runner
alternates Go-first and C#-first launch order across samples, and no process is
reused between samples. Before every process launch the runner reads
the same verified physical input list, project configuration files, and
discovered `package.json` files into a throwaway buffer to establish a common
warm OS file-cache state. The process then runs one or more complete untimed
warmup passes before its single measured pass.

Every benchmark child is restricted to at most two allowed CPU cores. The
runner intersects the current affinity mask with the lowest two available
processors and applies that mask to each child immediately after launch. It
also sets `GOMAXPROCS` and `DOTNET_PROCESSOR_COUNT`; the Go probe applies
`runtime.GOMAXPROCS(effectiveCores)`, and the C# probe re-applies
`Process.ProcessorAffinity` before loading anything. Both loaders run in their
real single-threaded mode.

Timed intervals cover only one load or one full-graph bind call. Process
startup, corpus lock validation, I/O prewarming, untimed preflight, warmup,
workload fingerprinting, JSON I/O, and report writes are outside the timers.
The total interval is the sum of the load and bind intervals. The GC remains
enabled with its normal runtime configuration; the harness never calls a
forced collection or disables/concurrency-tunes the GC.

The post-pass `Analyze` workload fingerprint hashes in-memory source text,
counts reachable AST nodes, and canonicalizes resolution tables. It performs no
file I/O and is never inside the load or bind timers. The runner's I/O prewarm
and the preflight/warmup graph passes are outside the measured interval too.

Both runtimes report, separately for load, bind, and total:

- elapsed nanoseconds;
- allocated bytes;
- loaded file count, plus bound file count for bind and total;
- per-sample values and the median across isolated samples.

Allocation counters have intentionally distinct runtime meanings: Go uses
`runtime.MemStats.TotalAlloc` deltas, while C# uses precise
`GC.GetTotalAllocatedBytes` managed allocation deltas. The reports provide raw
measurements under the same input, I/O, process, and CPU constraints. They do
not compute or claim a speed advantage, and absolute numbers depend on the
machine, runtime version, and background load.

## Usage

Prerequisites are the pinned .NET 11 SDK and a local Go 1.27.4 toolchain. The
runner never downloads modules or toolchains. It forces `GOTOOLCHAIN=local`,
`GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`, requires Go 1.27.4 exactly, and
builds C# in Release with `dotnet -m:1 -nr:false --disable-build-servers`.

The default upstream resolver first checks the sibling `../upstream/tsc` tree,
then falls back to `.reference/TypeScript/tsc`. Pass either the checkout root or
its `internal` directory explicitly:

```powershell
$env:TSCS_GRAPH_CORPUS_VUE_ROOT = '<vue-root>'
$env:TSCS_GRAPH_CORPUS_HONO_ROOT = '<hono-root>'

pwsh eng/bench/project/run-project-benchmark.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -Warmup 1 -Batches 5
```

Equivalence-only preflight for both corpora:

```powershell
pwsh eng/bench/project/run-project-benchmark.ps1 -VerifyOnly `
  -Upstream .reference/TypeScript/tsc/internal
```

Useful controls include `-Corpus vue|hono`, `-SkipBuild` to reuse binaries built
under this directory, `-Batches` for the number of isolated samples per runtime
and corpus, `-Warmup` for untimed full passes per sample, and `-Report` for an
alternate output path. `-SkipBuild` still reruns upstream validation, lock
validation, workload verification, I/O prewarming, and isolated measurements.

## Profiling mode

Both probes also expose a diagnostic `profile` subcommand. It is explicitly
separate from the official workload-verified `measure` entry point:

```powershell
dotnet eng/bench/project/bin/Release/net11.0/ProjectBenchmark.dll profile `
  --corpus vue --root '<vue-root>' --expected '<workload.json>' `
  --warmup 10 --iterations 10 --output '<profile.json>'

eng/bench/project/.scratch/project-benchmark/bin/project-benchmark-go.exe profile `
  --corpus vue --root '<vue-root>' --expected '<workload.json>' `
  --warmup 10 --iterations 10 --cpuprofile '<cpu.pprof>' `
  --memprofile '<alloc.pprof>' --output '<profile.json>'
```

`profile` performs one untimed preflight load, bind, and workload audit, then
`--warmup` complete load-and-bind passes without the hash/AST summary, followed
by `--iterations` measured-scope load-and-bind passes. Its `verificationAudit`
object reports the time and allocation cost of the benchmark's own workload
fingerprint separately. The C# report records `profileWindowStartUtc` and
`profileWindowEndUtc` so an EventPipe trace collected from process start can be
filtered to the post-warmup window; the C# probe can be launched under
`dotnet-trace collect --profile dotnet-sampled-thread-time,gc-verbose -- ...`
for allocation-tick and sampled-thread stacks. Go CPU profiling starts and stops around
the same measured iterations; Go allocation profiles cover the complete
steady load-and-bind process.

The runner creates an ignored offline modfile and sum file under
`eng/bench/project/.scratch/project-benchmark/`, verifies through `go list` that
the upstream module plus `internal/compiler` and `internal/binder` resolve to
the explicit upstream checkout, then builds the Go probe. The C# project uses
the unique assembly name `ProjectBenchmark` and a normal `ProjectReference` to
`src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`. Build-scoped
`InternalsVisibleTo("ProjectBenchmark")` access is injected only by
`ProjectBenchmarkFriend.targets`; no production file is modified.

## Artifacts and limits

Generated files stay under the ignored
`eng/bench/project/.scratch/project-benchmark/` directory by default:

- `verify-<corpus>-go.json` and `verify-<corpus>-csharp.json`;
- `workload-<corpus>.json` (the expected workload passed to each measurement);
- `sample-<corpus>-<runtime>-<n>.json` (isolated process outputs);
- `report.json` (combined equivalence, raw samples, medians, and runtime
  metadata).

Reports contain normalized `<ROOT>/...` or `bundled:///libs/...` identities and
locked digests, never machine-specific absolute corpus roots. The benchmark
does not include checker construction latency, semantic checking, emit,
incremental reuse, editor/watch work, or full-compilation claims.
