# UTF-8 helper semantics and microbenchmark

Apache-2.0 modifications for TypeScriptCS. The implementation under test is
`src/TypeScriptCS.Core/Scanner/ScannerUTF8.cs`, translated from the UTF-8 and
scanner behavior of microsoft/TypeScript v7.1.2, commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7` (`.reference/TypeScript/tsc/internal`).
Go's `unicode/utf8` defines the one-byte invalid-sequence replacement behavior.

`Utf8PerfVerifier` has two modes:

- `verify` (default) checks `Encode` and `Decode` against a frozen reference of
  the pre-optimization algorithms. It covers all 65,536 UTF-16 code units,
  all 1,112,064 non-surrogate Unicode scalars in one round trip, exhaustive
  one- and two-byte inputs, boundary and randomized three-/four-byte inputs,
  invalid UTF-8 (including overlongs, truncated sequences, surrogate encodings,
  and lone continuation bytes), and high/low surrogate placement cases.
- `benchmark` measures isolated, in-memory `Encode`, valid `Decode`, and invalid
  `Decode` workloads. It separates warmup, measured batches, medians, allocated
  bytes, and GC counts without disabling GC. Workload construction and file I/O
  are outside the timers. `--compare-reference` also measures the frozen legacy
  `UTF8.GetBytes`/`StringBuilder` implementations in the same process for a
  controlled allocation and timing comparison.

Run through the shared offline verifier harness from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name utf8perf -UpstreamRoot ../upstream/tsc/internal
```

Run directly with a recorded benchmark report:

```powershell
dotnet build eng/verify/utf8perf/Utf8PerfVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/utf8perf/bin/Release/net11.0/Utf8PerfVerifier.dll verify
dotnet eng/verify/utf8perf/bin/Release/net11.0/Utf8PerfVerifier.dll benchmark `
  --label after `
  --compare-reference `
  --output .scratch/utf8perf/after.json `
  --warmup 3 --batches 11 --iterations 4
```

The project has the unique assembly name `Utf8PerfVerifier` and uses a normal
`ProjectReference` to the real Core project. `Utf8PerfFriend.targets` supplies
the exact build-scoped `InternalsVisibleTo` grant. The upstream Go Unicode
comparison is run with the existing `eng/verify/stringutil` verifier, and the
real scanner comparison is run with `eng/verify/scanner` (plus `comments` and
`rescan`); all are included in the verification report for this change.
