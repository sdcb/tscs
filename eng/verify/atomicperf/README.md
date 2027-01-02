# Composite-node Facts allocation verification

Source: microsoft/TypeScript v7.1.2, commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`.reference/TypeScript/tsc/internal/ast/ast.go` and
`.reference/TypeScript/tsc/internal/ast/ast_generated.go`.
Apache-2.0 modifications for TypeScriptCS.

The Go AST embeds `sync/atomic.Uint32` directly in `CompositeBase`, so every
composite node starts with zero-initialized atomic storage and clone/update
construction creates fresh storage. The C# port represents that storage with
the reference type `AtomicUInt32`. Composite nodes now keep a nullable
backing field and publish one `AtomicUInt32` through
`AtomicUInt32.GetOrCreate` on first `Facts` access. The publication uses a
volatile read followed by `Interlocked.CompareExchange`, so all racing readers
receive the same winner and the published value starts at zero.

This preserves the observable contract while avoiding allocations during
ordinary parsing, where no composite-node facts are read:

- repeated `Facts` reads on one node return the same object reference;
- distinct nodes, clones, and changed updates own distinct `AtomicUInt32`
  objects and start at zero;
- unchanged updates keep the original node and its existing object identity;
- `Load`, `Store`, `Swap`, `CompareAndSwap`, and wrapping `Add` retain their
  uint32 semantics under concurrent access;
- `SourceFile.Clone` and changed `UpdateSourceFile` results publish fresh
  zero-valued cells instead of copying the source cell.

The verifier has the unique assembly identity `AtomicPerfVerifier` and uses a
`ProjectReference` to the real `TypeScriptCS.Core` project.
`AtomicPerfVerifierFriend.targets` adds only the build-scoped exact
`InternalsVisibleTo("AtomicPerfVerifier")` grant. No production project file,
reflection, dynamic code, or unsafe code is used.

## What is verified

- Direct atomic operations, including uint32 wraparound and failed/successful
  compare-and-swap behavior.
- Deferred first allocation: the first `Facts` read allocates the cell, while
  repeated reads allocate nothing and preserve reference identity.
- Parsed fixture traversal checking every `ICompositeBase` node for unique,
  zero-initialized, stable `AtomicUInt32` identity.
- Representative generated-node and `SourceFile` update/clone behavior,
  including hooks, preserved Flags/Loc, shared children, and isolated facts.
- 128 synchronized races where eight threads first-read the same new node and
  must all observe one identical published reference.
- Eight concurrent threads performing 10,000 `Add(1)` calls each, verifying the
  final value and that every return value from 1 through 80,000 appears once.
- A read-only Go overlay oracle at
  `oracle/atomicperf_oracle_test.go` that runs against the pinned upstream
  `internal/ast` package and emits the same 26 atomic, update, clone, and
  `SourceFile` trace lines for byte-for-byte comparison.
- Optional locked-corpus verification over the 125 Vue and 157 Hono files
  selected by `eng/oracle/parse-corpus/locked-corpus/*.sha256`. Every manifest
  and file digest is checked, and all 82,821 reachable composite nodes must
  expose unique, stable, zero-initialized facts cells.

## Usage

Build the real Core project and verifier from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/atomicperf/AtomicPerfVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/atomicperf/bin/Release/net11.0/AtomicPerfVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --oracle eng/verify/atomicperf/oracle/atomicperf_oracle_test.go
```

Run the manifest through the shared verifier runner:

```powershell
pwsh eng/verify/run.ps1 -Name atomicperf `
  -UpstreamRoot .reference/TypeScript/tsc/internal -Configuration Release
```

Add both corpus roots, either through `--vue-root`/`--hono-root` or the existing
`TSCS_PARSE_CORPUS_VUE_ROOT`/`TSCS_PARSE_CORPUS_HONO_ROOT` environment
variables, to include corpus identity validation. Corpus roots are runtime
inputs and are never stored in this directory.

Run the allocation benchmark over the locked 282-file manifests:

```powershell
$env:DOTNET_TieredCompilation = '0'
dotnet eng/verify/atomicperf/bin/Release/net11.0/AtomicPerfVerifier.dll `
  --benchmark --vue-root <vue-root> --hono-root <hono-root> `
  --warmup 3 --batches 9 --iterations 1
```

The benchmark hashes every manifest entry before timing, preloads decoded
sources, keeps GC enabled, and measures allocations on the parsing thread.
Disabling tiered compilation removes runtime tiering allocation noise from
the comparison, while GC and collection reporting remain active.

## Measurements

Measurements used .NET SDK 11.0.101 and runtime 11.0.1 Release builds. Baseline
and optimized executables were run as separate alternating processes over the
same verified locked inputs. Both produced the same parse checksum
`492454E181276F75`, `282` files, `82,821` reachable composite nodes, three Gen0
collections per batch, and zero Gen1/Gen2 collections.

With `DOTNET_TieredCompilation=0`, `--warmup 3 --batches 9 --iterations 1`, all
seven alternating process pairs produced identical allocation totals:

| Metric | Baseline | Lazy `Facts` | Change |
| --- | ---: | ---: | ---: |
| Allocated bytes per 282-file batch | 48,680,576 | 46,672,952 | -2,007,624 (-4.12%) |
| Allocated bytes per file parse | 172,626.2 | 165,506.9 | -7,119.3 |

The saving is exactly `83,651 * 24 = 2,007,624` bytes: the baseline allocates
83,651 independent 24-byte `AtomicUInt32` objects during a corpus pass. Of
those, 82,821 remain reachable as final-tree composite nodes; 830 belong to
speculative or superseded parser nodes that are not in the final tree. The lazy
version allocates none while parsing. End-to-end parse timings varied with host
load and showed no consistent wall-clock change, so allocation is the stable
measured benefit.

Without forcing a tiering mode, a single warmup-2/batches-5 pair measured
50,307,488 bytes baseline versus 48,299,864 bytes optimized, again exactly
2,007,624 bytes lower with the same checksum.
