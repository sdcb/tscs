# Keyword lookup Go differential and allocation verification

Apache-2.0 modifications for TypeScriptCS. The implementation under test is
`src/TypeScriptCS.Core/Scanner/ScannerKeywords.cs`, translated from
microsoft/TypeScript v7.1.2, commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`
(`.reference/TypeScript/tsc/internal/scanner/scanner.go`).

`LookupKeyword` checks the UTF-16 length and first character before scanning for
non-ASCII input. ASCII text has identical UTF-16 and UTF-8 lengths and byte
values, so it uses the same length, first, second, and last-byte hash formula as
Go without allocating an encoded byte array. Non-ASCII text, unpaired
surrogates, noncharacters, and embedded NUL characters return `Unknown`; the
initial `Length` access preserves `NullReferenceException` for a null string.

## Go differential and zero-allocation verifier

Run the verifier through the shared offline harness:

```powershell
pwsh eng/verify/run.ps1 -Name keywordperf -UpstreamRoot ../upstream/tsc/internal
```

`KeywordPerfVerifier` uses the unique assembly name `KeywordPerfVerifier` and a
normal project reference to the real Core project. `KeywordPerfFriend.targets`
provides the exact build-scoped `InternalsVisibleTo` grant.

The verifier launches a read-only Go overlay test in the upstream `scanner`
package using Go 1.27.4. It compares all upstream keyword entries, their kind
numbers, and their hash slots; 340,944 UTF-16 cases covering every code unit at
five positions, valid and unpaired surrogates, non-ASCII and noncharacter
values, embedded NULs, and deterministic mixed strings; and 71,081 raw-byte
cases covering every one- and two-byte input, truncated and overlong sequences,
surrogate encodings, and deterministic invalid byte strings. Raw cases include
checks of `KeywordHash` against Go. A final allocation gate performs 38,912
`LookupKeyword` and `GetIdentifierToken` calls and requires zero bytes allocated
on the current managed thread.

## Reproducible keyword table generation

The generator reads the upstream keyword map, bounds, and perfect-hash
multiplier and emits a canonical dictionary and slot inventory:

```powershell
pwsh eng/verify/keywordperf/generate-keyword-table.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -OutputPath .scratch/keyword-table.generated.txt

pwsh eng/verify/keywordperf/generate-keyword-table.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -Check
```

`-Check` verifies that the checked-in C# keyword map, bounds, and multiplier
match upstream and remain collision-free across the 256 hash slots.

## Locked 282-input parser benchmark

The real Go/C# parser comparison and allocation benchmark remains in
`eng/bench/parser`. Run it against the locked 282-input corpus with the manifest
roots supplied through `TSCS_PARSE_CORPUS_VUE_ROOT` and
`TSCS_PARSE_CORPUS_HONO_ROOT`:

```powershell
pwsh eng/bench/parser/run-parser-benchmark.ps1 `
  -Upstream ../upstream/tsc/internal `
  -Warmup 2 -Batches 5 -Iterations 1 `
  -RequireFullCoverage
```

The runner validates both SHA-256 manifests, requires 282/282 Go-matched syntax
trees and diagnostics, and records median elapsed time, allocated bytes, and GC
counts for both runtimes. The keyword verifier does not replace or alter this
existing benchmark or any existing verification project.
