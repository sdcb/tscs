# Allocation profile after JSDoc and binder-delegate optimizations

Scope: real project-graph load and full-graph bind for the locked Vue and Hono
corpora on TypeScriptCS mainline `65cecd6` (.NET 11.0.1, x64, Release). This
report measures managed allocation volume; it does not measure live retained
heap, type checking, emit, or incremental updates. Type checking, emit, and
incremental work remain outside the benchmark boundary.

The mainline already contains both prior allocation optimizations: bounded
JSDoc source views (`65cecd6`) and the per-binder cached traversal visitor
(`d1341fa`, an ancestor of `65cecd6`). Neither JSDoc allocation sites nor
binder-delegate construction appear in the top stacks below. Remaining cost is
dominated by file/UTF-8 transcoding, parser node/text materialization, and
binder symbol and arena allocation.

## Inputs and validation

The source-capture boundary is
`.reference/TypeScript/tsc/internal` at microsoft/TypeScript v7.1.2
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. No upstream files were
modified.

Both corpus roots passed `eng/oracle/graph-corpus/verify-locked-corpus.ps1`
before measurement. The C# verifier reproduced the locked full workload and
bound graph:

| Corpus | Loaded files | Physical | Bundled | AST nodes | Symbols | Input text bytes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Vue | 307 | 259 | 48 | 470,271 | 84,318 | 7,340,136 |
| Hono | 331 | 266 | 65 | 375,626 | 78,263 | 6,391,731 |

| Corpus | Graph digest | Bind digest | Workload digest |
| --- | --- | --- | --- |
| Vue | `a1d2dd0b92db666d3785f1232d6b8df155ceb5d0af073a638c4957f73453f0b9` | `fbf62a71d1c3f1d724235bf35a142864a93231d3a8c35f1781ab4d1e20b3992a` | `cd88cf98f8446936326ac8b168c88476d30c01cc84f8c068f703c6cc6f67e29c` |
| Hono | `56890bc1228e50fa582435980ebca22c72b084e89de8bcc941979e6e5be4aadb` | `2210836ea1a1e59c1f3a87e7b27f237f020aca72f07c3b309eea15f08907e978` | `13813a3b0e419804cbe1df7e05c2dac2fc8becb1a4a66bfa24dcc16cd6905b40` |

## Baseline and coverage

The project benchmark was built in Release with project output redirected
under `eng/bench/allocprofile/.scratch/artifacts`; no production or
`eng/bench/project` output directory was modified. `ProjectBenchmark measure`
uses two-core affinity and `GC.GetTotalAllocatedBytes(precise: true)`.

Managed allocation per complete pass (MiB is 1,048,576 bytes):

| Corpus | Baseline sample | Load | Bind | Total |
| --- | --- | ---: | ---: | ---: |
| Vue | untraced profile, median of 5 passes after 2 warmups | 93,214,448 B (88.90 MiB) | 24,403,448 B (23.27 MiB) | 117,600,704 B (112.15 MiB) |
| Vue | 3 fresh-process `measure` runs, 2 warmups | 93,852,736 B (89.50 MiB) | 24,413,504 B (23.28 MiB) | 118,259,544 B (112.78 MiB) |
| Hono | untraced profile, median of 5 passes after 2 warmups | 81,329,024 B (77.56 MiB) | 22,094,112 B (21.07 MiB) | 103,423,360 B (98.63 MiB) |
| Hono | 3 fresh-process `measure` runs, 2 warmups | 81,869,648 B (78.08 MiB) | 22,097,760 B (21.07 MiB) | 103,967,408 B (99.15 MiB) |

Fresh-process total allocation ranges were 117,693,248..118,259,544 bytes for
Vue and 103,613,264..103,967,408 bytes for Hono. The slightly higher
fresh-process median is consistent with first-pass runtime/JIT activity; use
the fresh-process mode for release comparisons and the steady profile for
site-level attribution.

## EventPipe allocation stacks

Collection used the locally installed `dotnet-trace` 11.0.756701:

`--profile dotnet-sampled-thread-time,gc-verbose --buffering-mode Block`,
with `warmup=2` and `iterations=3`. The existing
`project profileWindowStartUtc/profileWindowEndUtc` fields filtered the trace
to the three measured load+bind passes. The trace was read offline with the
TraceEvent assembly shipped with `dotnet-trace`; no network access or tool
installation was used.

The analyzer:

- read `Microsoft-Windows-DotNETRuntime` `GC/AllocationTick` events
  (event ID 10) and summed `AllocationAmount64`;
- filtered to the reported UTC profile window, then mapped each event to load
  or bind by reconstructing the six phase intervals from the per-pass
  `elapsedNs` values, scaled to the reported window span;
- collected the leaf-to-root `CallStack()`, trimmed only benchmark-launcher
  frames below `ProjectWorkload.Load` or `BindSourceFiles`, and collapsed
  immediately repeated identical recursive frames;
- grouped by full normalized stack, leaf allocation frame, first
  `TypeScriptCS.*` frame, inclusive method, and allocation type.

| Corpus | Passes | Ticks (load / bind) | Actual load | Sampled load | Actual bind | Sampled bind | Actual total | Sampled total | Ratio | Other |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Vue | 3 | 3,070 (2,384 / 686) | 280,445,464 B | 280,762,240 B | 73,215,456 B | 73,071,496 B | 353,660,920 B | 353,833,736 B | 1.000489 | 0 B |
| Hono | 3 | 2,724 (2,110 / 614) | 244,055,992 B | 244,981,136 B | 66,267,352 B | 65,452,176 B | 310,323,344 B | 310,433,312 B | 1.000354 | 0 B |

The sampled-to-actual ratio is 1.0005 for Vue and 1.0004 for Hono, with every
window tick assigned to load or bind. Tick weights approximate sampled
allocation bytes and tick counts are not object counts; the near-unit ratio
establishes coverage of the unscoped allocation counters.

## Top 10 full allocation stacks

Names below omit the `TypeScriptCS.` prefix and method parameter signatures;
grouping used the full TraceEvent method names and signatures. MiB and percent
are over the combined three-pass window.

Notation used only to keep the tables readable:

- `G` = `Compiler.Graph.ProgramGraphLoader+Builder.LoadSourceFile <-
  Compiler.Graph.ProgramGraphLoader+Builder.LoadTask <-
  Compiler.Graph.ProgramGraphLoader+Builder.Build <-
  Compiler.Graph.ProgramGraphLoader.TryLoadFromConfigFile <-
  Compiler.Graph.ProgramGraphLoader.LoadFromConfigFile <-
  ProjectBenchmark.ProjectWorkload.Load`
- `GB` = `Compiler.Graph.GraphFileSystem+BundledWrappingFileSystem.ReadFile
  <- G`
- `P` = `Parser.Parser.ParseSourceFile <- G`

### Vue

| # | MiB | % window | Ticks | Leaf -> root stack (types triggered) |
| ---: | ---: | ---: | ---: | --- |
| 1 | 19.18 | 5.68 | 113 | `Vfs.OsVfs.OsFileContent.TryRead <- Vfs.OsVfs.OsFS.ReadFile <- G` (`System.String`) |
| 2 | 9.29 | 2.75 | 55 | `System.Text.Encoding.GetString <- Vfs.OsVfs.OsFileContent.Decode <- Vfs.OsVfs.OsFileContent.TryRead <- Vfs.OsVfs.OsFS.ReadFile <- GB` |
| 3 | 8.56 | 2.54 | 57 | `System.IO.File.ReadAllBytes <- Vfs.OsVfs.OsFileContent.TryRead <- Vfs.OsVfs.OsFS.ReadFile <- G` (`System.Byte[]`) |
| 4 | 5.78 | 1.71 | 11 | `System.Text.Encoding.GetBytes <- P` (`System.Byte[]`) |
| 5 | 5.13 | 1.52 | 32 | `System.GC.<AllocateUninitializedArray>g__AllocateNewArrayWorker|77_0 <- P` (`System.Byte[]`) |
| 6 | 4.88 | 1.45 | 34 | `System.IO.File.ReadAllBytes <- Vfs.OsVfs.OsFileContent.TryRead <- GB` |
| 7 | 3.25 | 0.96 | 22 | `System.GC.<AllocateUninitializedArray>g__AllocateNewArrayWorker|77_0 <- Scanner.ScannerUTF8.Encode <- Scanner.Scanner.SetText <- Parser.Parser.InitializeState <- P` |
| 8 | 3.05 | 0.90 | 7 | `System.Text.Encoding.GetBytes <- Scanner.ScannerUTF8.Encode <- Scanner.Scanner.SetText <- Parser.Parser.InitializeState <- P` |
| 9 | 3.04 | 0.90 | 30 | `Parser.Parser.ParseTypeMember <- Parser.Parser.ParseObjectTypeMembers <- Parser.Parser.ParseInterfaceDeclaration <- Parser.Parser.ParseDeclaration <- Parser.Parser.ParseSourceFileWorker <- P` |
| 10 | 2.94 | 0.87 | 29 | `Compiler.Graph.ProgramGraphLoader+Builder.ResolveImportsAndModuleAugmentations <- G` |

### Hono

| # | MiB | % window | Ticks | Leaf -> root stack (types triggered) |
| ---: | ---: | ---: | ---: | --- |
| 1 | 10.80 | 3.65 | 68 | `Vfs.OsVfs.OsFileContent.TryRead <- Vfs.OsVfs.OsFS.ReadFile <- G` (`System.String`) |
| 2 | 7.52 | 2.54 | 25 | `System.Text.Encoding.GetBytes <- P` (`System.Byte[]`) |
| 3 | 6.11 | 2.06 | 38 | `Vfs.OsVfs.OsFileContent.TryRead <- GB` (`System.String`) |
| 4 | 4.93 | 1.66 | 33 | `System.GC.<AllocateUninitializedArray>g__AllocateNewArrayWorker|77_0 <- P` |
| 5 | 4.93 | 1.66 | 36 | `System.IO.File.ReadAllBytes <- Vfs.OsVfs.OsFileContent.TryRead <- Vfs.OsVfs.OsFS.ReadFile <- G` |
| 6 | 4.85 | 1.64 | 35 | `System.IO.File.ReadAllBytes <- Vfs.OsVfs.OsFileContent.TryRead <- GB` |
| 7 | 3.95 | 1.33 | 39 | `Parser.Parser.ParseTypeMember <- Parser.Parser.ParseObjectTypeMembers <- Parser.Parser.ParseInterfaceDeclaration <- Parser.Parser.ParseDeclaration <- Parser.Parser.ParseToplevelStatement <- Parser.Parser.ParseListIndexCore <- Parser.Parser.ParseListIndex <- Parser.Parser.ParseSourceFileWorker <- P` |
| 8 | 3.24 | 1.10 | 32 | `Parser.Parser.ParseParameterEx <- Parser.Parser.ParseParametersWorker <- Parser.Parser.ParseTypeMember <- Parser.Parser.ParseObjectTypeMembers <- Parser.Parser.ParseInterfaceDeclaration <- Parser.Parser.ParseDeclaration <- Parser.Parser.ParseToplevelStatement <- Parser.Parser.ParseListIndexCore <- Parser.Parser.ParseListIndex <- Parser.Parser.ParseSourceFileWorker <- P` |
| 9 | 2.49 | 0.84 | 3 | `System.Text.Encoding.GetBytes <- Scanner.ScannerUTF8.Encode <- Scanner.Scanner.SetText <- Parser.Parser.InitializeState <- P` |
| 10 | 2.25 | 0.76 | 22 | `P` (`Scanner.ErrorCallback`, `Parser`, `System.Byte[]`) |

The full-top-10 tables are intentionally literal. For example, decoder
allocations are spread across many parser lookahead stacks, so
`ScannerUTF8.Decode` is the largest load allocation site even though no
single complete decoder stack exceeds the list below. The logical site tables
and bind stacks expose that structure.

## Bind stacks and site attribution

Full binder stacks differ mostly in the enclosing AST recursion depth. To
avoid ranking syntax nesting rather than allocation cause, the bind tables
below group the unchanged leaf-to-handler prefix and stop at the first
`Binder.Bind` frame. The exact untruncated stacks remain in
`eng/bench/allocprofile/.scratch/traces/analysis-{vue,hono}-steady.json`.
Percentages are of sampled bind bytes (Vue 69.69 MiB, Hono 62.42 MiB).

### Vue bind site stacks

| # | MiB | % bind | Ticks | Prefix through first `Binder.Bind` |
| ---: | ---: | ---: | ---: | --- |
| 1 | 6.70 | 9.61 | 66 | `SymbolWithData..ctor <- NewSymbol <- DeclareSymbolEx <- DeclareSymbol <- DeclareSymbolAndAddToSymbolTable <- BindParameter <- Bind` |
| 2 | 4.16 | 5.97 | 41 | `SymbolWithData..ctor <- NewSymbol <- DeclareSymbolEx <- DeclareSymbol <- DeclareSymbolAndAddToSymbolTable <- BindPropertyOrMethodOrAccessor <- BindPropertyWorker <- Bind` |
| 3 | 2.54 | 3.64 | 25 | `NewFlowNode <- BindContainer <- Bind` |
| 4 | 1.93 | 2.77 | 19 | `SymbolWithData..ctor <- NewSymbol <- DeclareSymbolEx <- DeclareSymbol <- DeclareSymbolAndAddToSymbolTable <- BindPropertyOrMethodOrAccessor <- Bind` |
| 5 | 1.83 | 2.62 | 18 | `NewSymbol <- DeclareSymbolEx <- DeclareSymbol <- DeclareSymbolAndAddToSymbolTable <- BindParameter <- Bind` |
| 6 | 1.73 | 2.48 | 17 | `SymbolWithData..ctor <- NewSymbol <- DeclareSymbolEx <- DeclareSymbol <- DeclareModuleMember <- DeclareSourceFileMember <- DeclareSymbolAndAddToSymbolTable <- Bind` |
| 7 | 1.52 | 2.18 | 15 | `BindParameter <- Bind` (`<>c__DisplayClass100_0`) |
| 8 | 1.42 | 2.04 | 14 | `SymbolWithData..ctor <- NewSymbol <- BindFunctionOrConstructorType <- Bind` |
| 9 | 1.22 | 1.75 | 12 | `DeclareSymbolEx <- DeclareSymbolAndAddToSymbolTable <- BindParameter <- Bind` |
| 10 | 1.22 | 1.75 | 12 | `Arena<...>.AllocateZeroed <- NewSlice <- NewSlice1 <- NewSingleDeclaration <- AddDeclarationToSymbol <- DeclareSymbolEx <- DeclareSymbol <- DeclareSymbolAndAddToSymbolTable <- BindPropertyOrMethodOrAccessor <- BindPropertyWorker <- Bind` |

### Hono bind site stacks

| # | MiB | % bind | Ticks | Prefix through first `Binder.Bind` |
| ---: | ---: | ---: | ---: | --- |
| 1 | 4.06 | 6.50 | 40 | `SymbolWithData..ctor <- NewSymbol <- DeclareSymbolEx <- DeclareSymbol <- DeclareSymbolAndAddToSymbolTable <- BindParameter <- Bind` |
| 2 | 3.96 | 6.35 | 39 | `DeclareSymbolEx <- DeclareSymbolAndAddToSymbolTable <- BindParameter <- Bind` |
| 3 | 2.34 | 3.75 | 23 | `DeclareSymbolEx <- DeclareSymbolAndAddToSymbolTable <- BindPropertyWorker <- Bind` |
| 4 | 2.24 | 3.58 | 22 | `BindParameter <- Bind` (`<>c__DisplayClass100_0`) |
| 5 | 1.83 | 2.93 | 18 | `NewFlowNode <- BindContainer <- Bind` |
| 6 | 1.83 | 2.93 | 18 | `Arena<...>.AllocateZeroed <- NewSlice <- NewSlice1 <- NewSingleDeclaration <- AddDeclarationToSymbol <- DeclareSymbolEx <- DeclareSymbol <- DeclareSymbolAndAddToSymbolTable <- BindParameter <- Bind` |
| 7 | 1.83 | 2.93 | 18 | `NewSymbol <- DeclareSymbolEx <- DeclareSymbol <- DeclareSymbolAndAddToSymbolTable <- BindParameter <- Bind` |
| 8 | 1.73 | 2.77 | 17 | `SymbolWithData..ctor <- NewSymbol <- DeclareSymbolEx <- DeclareSymbol <- DeclareSymbolAndAddToSymbolTable <- BindPropertyOrMethodOrAccessor <- BindPropertyWorker <- Bind` |
| 9 | 1.62 | 2.60 | 16 | `SymbolWithData..ctor <- NewSymbol <- BindFunctionOrConstructorType <- Bind` |
| 10 | 1.42 | 2.28 | 14 | `DeclareSymbolEx <- DeclareSymbolAndAddToSymbolTable <- BindPropertyOrMethodOrAccessor <- Bind` |

## Leading leaf allocation sites

Leaf-frame attribution is affected by JIT inlining: for example, the three
`SymbolWithData` construction frames shift between `SymbolWithData..ctor`,
`NewSymbol`, and `DeclareSymbolEx`. Use the combined type and stack evidence
below rather than treating those three rows as independent owners.

### Load phase

| # | Vue leaf site (MiB, % load) | Hono leaf site (MiB, % load) |
| ---: | --- | --- |
| 1 | `ScannerUTF8.Decode` 22.82, 8.52% | `ScannerUTF8.Decode` 18.79, 8.04% |
| 2 | `OsFileContent.TryRead` 19.18, 7.16% | `OsFileContent.TryRead` 17.01, 7.28% |
| 3 | `File.ReadAllBytes` 13.44, 5.02% | `Parser.ParseParameterEx` 13.62, 5.83% |
| 4 | `Parser.ParseParameterEx` 12.80, 4.78% | `Encoding.GetBytes` 12.59, 5.39% |
| 5 | `Encoding.GetBytes` 11.09, 4.14% | `File.ReadAllBytes` 10.82, 4.63% |
| 6 | `CreateIdentifierWithDiagnostic` 10.26, 3.83% | `CreateIdentifierWithDiagnostic` 10.46, 4.48% |
| 7 | `Parser.ParseNonArrayType` 9.44, 3.52% | `Parser.ParseTypeMember` 9.84, 4.21% |
| 8 | `Encoding.GetString` 9.29, 3.47% | `TsPath.GetEncodedRootLength` 9.05, 3.87% |
| 9 | `GC.AllocateUninitializedArray` 8.38, 3.13% | `Parser.ParseNonArrayType` 5.97, 2.56% |
| 10 | `Parser.ParseTypeMember` 7.31, 2.73% | `GC.AllocateUninitializedArray` 5.43, 2.33% |

### Bind phase

| # | Vue leaf site (MiB, % bind) | Hono leaf site (MiB, % bind) |
| ---: | --- | --- |
| 1 | `SymbolWithData..ctor` 22.44, 32.20% | `SymbolWithData..ctor` 14.32, 22.94% |
| 2 | `Binder.NewSymbol` 7.72, 11.07% | `DeclareSymbolEx` 11.69, 18.73% |
| 3 | `Binder.NewFlowNode` 6.61, 9.48% | `Binder.NewSymbol` 5.38, 8.63% |
| 4 | `Arena<...>.AllocateZeroed` 5.49, 7.87% | `Arena<...>.AllocateZeroed` 4.68, 7.49% |
| 5 | `Binder.DeclareSymbolEx` 4.17, 5.98% | `List.AddWithResize` 4.30, 6.88% |
| 6 | `List.AddWithResize` 3.88, 5.56% | `ArenaArrayOwner..ctor` 4.17, 6.68% |
| 7 | `ArenaArrayOwner..ctor` 3.76, 5.39% | `Binder.NewFlowNode` 3.35, 5.37% |
| 8 | `List..ctor` 2.13, 3.06% | `Binder.BindParameter` 2.24, 3.58% |
| 9 | `SymbolTable.NewSymbolTableWithCapacity` 2.13, 3.06% | `SymbolExtraArena.New` 1.63, 2.60% |
| 10 | `SymbolTable.SetOrAdd` 1.93, 2.77% | `Slice.AppendIfUnique` 1.52, 2.44% |

## Remaining hotspot groups

These groups aggregate the three measured passes; divide by three for a
per-pass estimate.

| Finding | Vue | Hono | Implication |
| --- | ---: | ---: | --- |
| `OsFileContent.TryRead` + `Decode` first-TS-frame buckets | 41.91 MiB, 15.65% load | 31.64 MiB, 13.54% load | `File.ReadAllBytes` -> string decode accounts for a large load share. |
| `ScannerUTF8.Decode` + `Encode` buckets | 30.47 MiB, 11.38% load | 23.76 MiB, 10.17% load | The parser already receives decoded text, then re-encodes it in `Scanner.SetText`; scanner lookahead also materializes strings. |
| `ParseParameterEx` + `CreateIdentifierWithDiagnostic` + `ParseNonArrayType` + `ParseTypeMember` | 39.81 MiB, 14.87% load | 39.89 MiB, 17.09% load | Parser node/identifier/list construction is the other major load cluster. |
| `System.String` + `System.Byte[]` allocation types | 122.77 MiB, 45.84% load | 107.83 MiB, 46.16% load | Almost half of load allocation is text/byte materialization. |
| `SymbolData` + `Symbol` + `SymbolWithData` types | 33.01 MiB, 47.35% bind | 28.85 MiB, 46.22% bind | Symbol construction is the single largest bind cluster. |
| `List.AddWithResize` + `ArenaArrayOwner..ctor` | 7.64 MiB, 10.96% bind | 8.47 MiB, 13.56% bind | Collection/arena growth is the next bind cluster after symbols. |
| `Binder.BindParameter` closure type `<>c__DisplayClass100_0` | 1.52 MiB, 2.18% bind | 2.24 MiB, 3.58% bind | A per-call captured lambda in parameter binding remains visible. |
| `TsPath.GetEncodedRootLength` first-TS-frame bucket | 6.98 MiB, 2.61% load | 9.97 MiB, 4.27% load | `PathText.ToUtf8` allocates a full byte array before the common ASCII/root checks. |
| Parser `Ast.Visitor` type | 1.92 MiB, 0.72% load | 3.36 MiB, 1.44% load | Residual parser traversal/local-function delegates remain; binder's cached traversal delegate is not an allocation site. |

The JSDoc source-view work is holding: no `ParseJSDocComment` or JSDoc
scanner allocation stack appears in either Top 10, and JSDoc-related strings
are not a leading type. The binder delegate cache is also holding: bind stacks
show `ForEachChild` as a caller but no delegate-allocation leaf. The residual
`Ast.Visitor` observation is in parser loading paths such as
`FindChildNode` / `GetNodeAtPosition`, not in the binder pool.

## Recommended order of quantitative follow-up

1. **Remove avoidable `TsPath.GetEncodedRootLength` UTF-8 allocations.**
   The method calls `PathText.ToUtf8(path)` before checking the common POSIX,
   Windows-drive, and ASCII-prefix cases. A prefix-scanning implementation that
   preserves full UTF-8 byte semantics for URL/dynamic paths is isolated and
   low risk. Measured ceiling: 2.33 MiB/pass Vue and 3.32 MiB/pass Hono of load
   allocation. Accept only if the site bucket drops by at least 80% and the
   exact allocation delta is consistent with the counter change.

2. **Remove the `BindParameter` captured lambda.**
   The profile attributes 1.52 MiB (Vue) and 2.24 MiB (Hono) over three passes
   to `<>c__DisplayClass100_0` directly beneath `BindParameter`. Replace the
   capture with an allocation-free loop or static helper. This is a small
   total-share change, so use repeated steady passes plus the fresh-process
   protocol below. Expected delta is about 0.51 MiB/pass Vue and 0.75 MiB/pass
   Hono if the closure is fully removed.

3. **Eliminate duplicate whole-file UTF-8 encoding and review the raw-byte
   pipeline.** `Parser.InitializeState` calls `Scanner.SetText`, which
   re-encodes the already decoded source string;
   `CollectDynamicImportOrRequireCalls` also calls
   `ScannerUTF8.Encode(file.Text)` after parsing. Reuse the immutable raw UTF-8
   view (or the scanner's existing encoded buffer) while preserving UTF-8 byte
   offsets, BOM handling, and invalid-byte behavior. Measured scanner encode
   ceiling is 7.65 MiB/3 passes (Vue) and 4.97 MiB/3 passes (Hono), before the
   additional full-file scan path. This is the best structural load candidate,
   but it needs scanner/parser parity tests.

4. **Audit parser closures that survived the cached-parent/cached-binder
   work.** `FindChildNode` and `GetNodeAtPosition` create local
   functions/lambdas per traversal, and `ParseParametersWorker` creates a
   capturing list callback. Parser `Ast.Visitor` allocations alone are 0.72%
   (Vue) and 1.44% (Hono) of load, with additional display-class buckets
   visible on Hono. Replace captured callbacks with static state-bearing helpers
   where the Go control flow permits; verify no change to traversal order or
   stopping semantics.

5. **Pre-size binder arenas and collection growth before changing symbol
   object layout.** `List.AddWithResize` plus `ArenaArrayOwner..ctor`
   accounts for 11.0% (Vue) and 13.6% (Hono) of bind. Size hints and arena
   slab sizing can reduce copied arrays and owner allocations while preserving
   identity. Treat symbol representation separately: `SymbolData` + `Symbol`
   + `SymbolWithData` is 47.35% / 46.22% of bind, so reducing one object per
   symbol could be the largest win, but it must preserve Go reference
   identity, shared `SymbolData`, pooled-binder lifetime, and bind digests.
   Do not merge or pool those objects without the differential gates.

## Verifiable acceptance protocol

The following protocol gives a repeatable decision for each candidate change:

1. **Correctness before timing.** Build the candidate in Release under a
   scratch artifacts path and run `ProjectBenchmark verify` for both corpora
   with the locked roots. Require exact equality of all workload fields,
   `workloadDigest`, `bindDigest`, file counts, and symbol counts in the input
   table above. Any mismatch is a hard failure.

2. **Fresh-process allocation gate.** Run `ProjectBenchmark measure` in a new
   process per batch, two-core affinity, `--warmup 2`, for 7 interleaved
   baseline/candidate batches per corpus and alternated launch order. Use
   `GC.GetTotalAllocatedBytes(precise: true)` for load, bind, and total as the
   primary metrics. Report median, full range, and MAD. The current 3-batch
   total spans are 0.48% (Vue) and 0.34% (Hono), so a candidate must move the
   median beyond those baseline ranges and outside candidate variance; do not
   use traced elapsed time for a speed claim.

3. **Steady allocation and stack confirmation.** Run the untraced profile
   with `--warmup 2 --iterations 10` for deterministic allocation counters,
   then collect a new `dotnet-trace` with the same protocol. Require:
   - `Sampled total / actual total` between 0.98 and 1.02;
   - `otherSampledBytes == 0`;
   - the target stack or first-TypeScript-frame bucket falls by the expected
     amount (within the noise band of the selected group), while total
     allocation falls by at least `max(2 * baseline MAD, 0.5% of total)`;
   - no new stack becomes a larger share than the removed site.

   For the candidates above, the measured per-pass ceilings are useful
   falsification targets: about 2.33 / 3.32 MiB for Vue / Hono root-length
   encoding, 0.51 / 0.75 MiB for the `BindParameter` closure, 2.55 / 1.66 MiB
   for scanner encoding, and up to 11.00 / 9.62 MiB for the symbol trio (the
   last is a ceiling, not a one-line-object prediction).

4. **Targeted regressions.** After the two gates pass, run the relevant
   existing parser/scanner/tsPath/binder verifiers and the graph-corpus bind
   differential (`eng/oracle/graph-corpus/run-graph-corpus.ps1 -Bind`). Keep
   all production changes separate from this report; this profiler slice
   modifies no production source.

## Reproduction outline

The following paths are portable and contain no machine-specific roots:

```powershell
dotnet build eng/bench/project/ProjectBenchmark.csproj -c Release `
  --artifacts-path eng/bench/allocprofile/.scratch/artifacts `
  --disable-build-servers -m:1 -nr:false

dotnet eng/bench/allocprofile/.scratch/artifacts/bin/ProjectBenchmark/release/ProjectBenchmark.dll `
  verify --corpus vue --root '<vue-root>' `
  --output eng/bench/allocprofile/.scratch/verify-vue-csharp.json

dotnet-trace collect `
  --profile dotnet-sampled-thread-time,gc-verbose --buffering-mode Block `
  --output eng/bench/allocprofile/.scratch/traces/vue-steady.nettrace -- `
  dotnet eng/bench/allocprofile/.scratch/artifacts/bin/ProjectBenchmark/release/ProjectBenchmark.dll `
  profile --corpus vue --root '<vue-root>' `
  --expected eng/bench/allocprofile/.scratch/workload-vue.json `
  --warmup 2 --iterations 3 `
  --output eng/bench/allocprofile/.scratch/traces/profile-vue-steady.json
```

Repeat with `hono` and the Hono root. The ignored
`eng/bench/allocprofile/.scratch/traces/analysis-{vue,hono}-steady.json`
files retain the complete normalized stack frames and all per-phase Top 10
variants; no traces or binaries are part of the repository change.

## Limits

- Allocation tick events are sampled estimates; exact magnitudes come from
  the separate `GC.GetTotalAllocatedBytes` measurements.
- Phase assignment reconstructs load/bind boundaries from the profiler's
  reported elapsed intervals; the window has zero unassigned ticks in both
  corpora.
- The observations cover the locked Vue and Hono project graphs plus their
  resolved declarations and bundled libraries. They are not a claim about
  retained heap or about checker/emit workloads.
