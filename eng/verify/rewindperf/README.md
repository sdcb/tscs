# Scanner.Rewind verification and benchmark

Apache-2.0 modifications for TypeScriptCS. The implementation source is Microsoft
TypeScript v7.1.2 at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`.reference/TypeScript/tsc/internal/scanner/scanner.go`.

This verifier exercises the real `TypeScriptCS.Scanner.Scanner` and `TypeScriptCS.Parser.Parser`
through a `ProjectReference` to `src/TypeScriptCS.Core`. Its unique assembly identity is
`RewindPerfVerifier`, and `RewindPerfVerifierFriend.targets` adds only the build-scoped
`InternalsVisibleTo("RewindPerfVerifier")` needed to inspect every internal `ScannerState`
field and managed reference identity. No production friend assembly, reflection, dynamic code,
or unsafe code is used.

## What is verified

- Every `ScannerState` field is restored exactly after `Rewind`: `Pos`, `FullStartPos`,
  `TokenStart`, `Token`, `TokenValue`, `TokenFlags`, `CommentDirectives`, and
  `SkipJSDocLeadingAsterisks`.
- Null references, `string.Empty`, non-empty token strings, and comment-directive arrays retain
  exact reference identity. `Mark` returns an independent value snapshot, and scanner source
  configuration and readable UTF-8 source bytes survive rewind.
- LIFO and non-LIFO nested `Mark`/`Rewind` stacks replay the exact original token stream.
- Nested real parser `LookAhead` callbacks restore parser state, scanner state, token fields,
  diagnostics lengths, flags, and reference identities, including the false-returning path.
- An offline Go overlay oracle under `oracle/rewind_oracle_test.go` runs inside the read-only
  upstream `internal/scanner` package and emits every field of four deterministic nested
  Mark/Rewind scenarios. The C# verifier builds the same trace and compares it byte for byte.
- Optional locked-corpus benchmarking verifies the 125-entry Vue and 157-entry Hono SHA-256
  manifests and canonical tree digests, loads exactly those 282 files, and checks every file
  digest before timing in-memory parsing.

## Usage

Run the built-in state checks and Go differential oracle from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/rewindperf/RewindPerfVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/rewindperf/bin/Release/net11.0/RewindPerfVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --oracle eng/verify/rewindperf/oracle/rewind_oracle_test.go
```

The shared verifier runner can also discover the manifest at `verify.json`:

```powershell
pwsh eng/verify/run.ps1 -Name rewindperf -UpstreamRoot .reference/TypeScript/tsc/internal
```

Benchmark `Scanner.Rewind` directly and parse the locked 282-file corpus:

```powershell
dotnet eng/verify/rewindperf/bin/Release/net11.0/RewindPerfVerifier.dll `
  --skip-oracle --skip-state-checks --benchmark `
  --vue-root <vue-root> --hono-root <hono-root> `
  --manifest-dir eng/oracle/parse-corpus/locked-corpus `
  --warmup 3 --batches 9 --iterations 1 --direct-iterations 5000000
```

The default manifest directory is already `eng/oracle/parse-corpus/locked-corpus` when launched
from the repository root. Corpus roots are runtime inputs and are never stored in this project.
The timer covers only in-memory scanner/parser work; manifest hashing, file I/O, build time, and
warmup are excluded. GC remains enabled, and every batch reports managed allocations and GC
collection deltas. Both benchmark checksums are printed so before/after runs can be compared.

For the full-tree Go differential check over the locked corpus, run the existing parser harness:

```powershell
pwsh eng/bench/parser/run-parser-benchmark.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -VueRoot <vue-root> -HonoRoot <hono-root> -VerifyOnly
```

## Optimization and measurements

`Rewind` retains the upstream whole-struct assignment, which copies all fields and preserves both
managed references exactly. It is annotated with
`[MethodImpl(MethodImplOptions.AggressiveOptimization)]` so the JIT compiles that copy as optimized
code on its first call. On .NET 11.0.1, the unannotated method's Tier0 code calls
`CORINFO_HELP_BULK_WRITEBARRIER` to copy the 40-byte state, while optimized code emits two
`CORINFO_HELP_ASSIGN_REF` calls, one 16-byte vector move, and one 8-byte move with no bulk helper.
Fully optimized callers inline the same copy either way.

Measurements used .NET SDK 11.0.101 and runtime 11.0.1 in Release, with separate baseline and
optimized executables built from the same worktree and launched in alternating order on the same
machine. Baseline is `_state = state` without an attribute. Each process used `--skip-oracle
--skip-state-checks --benchmark`, 5,000,000 direct operations per batch, and the verified locked
282 files. All paired runs produced identical checksums.

Tier0-retained regime (`DOTNET_TC_CallCountingDelayMs=600000` and
`DOTNET_TC_OnStackReplacement=0`; 5 alternating process pairs, warmup 3, batches 9, iterations 1):

| Metric | Baseline median | Optimized median | Change |
| --- | ---: | ---: | ---: |
| `Scanner.Rewind` direct | 9.859 ns/op | 6.087 ns/op | -38.3% |
| Locked 282-file parse | 130.6448 ms | 127.6176 ms | -2.3% |
| Managed bytes per parse batch | 56,838,904 | 56,838,904 | unchanged |
| Gen0 collections per batch | 3 | 3 | unchanged |

The optimized executable was faster in all 5 parse pairs and all 5 direct pairs. Its parse
checksum was `492454E181276F75` in both builds. This regime exercises the same Tier0 bulk helper
observed in the CPU profile without changing JIT optimization levels.

Default steady-state regime (normal tiering, 5 alternating pairs, warmup 3, batches 9, iterations
2, direct 5,000,000 ops/batch): direct medians were 2.493 ns/op before and 2.426 ns/op optimized
(within noise), and locked-corpus parse medians were 98.1858 ms before and 98.7091 ms optimized
(+0.5%, within host load noise; both builds inline the identical optimized copy). Managed
allocation per batch was approximately 110.28 MB on both sides and checksums matched.

Fresh-process single-pass default tiering (15 alternating pairs, warmup 0, batches 1, iterations
1, direct 1 operation): locked-corpus parse median improved from 424.32 ms to 401.26 ms (-5.4%),
with the optimized executable faster in 11 of 15 pairs. Host load varied widely in this mode,
so the Tier0-retained paired result is the primary evidence for the code-generation change.
