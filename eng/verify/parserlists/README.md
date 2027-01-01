# Parser list engine verification

This verifier exercises `src/TypeScriptCS.Core/Parser/Parser.Lists.cs` against the read-only
microsoft/TypeScript v7.1.2 Go parser at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. It compiles `Program.cs` against the real
`TypeScriptCS.Core` project through a `ProjectReference`; it does not use parser stubs or a mocked
node factory. `ParserListsVerifierFriend.targets` adds the exact build-scoped
`InternalsVisibleTo("ParserListsVerifier")` item without changing production friend assemblies.

`ParseDelimitedListCore` supplies the real implementation behind the existing
`Parser.Variables.ParseDelimitedList` integration seam. An injected `ParseDelimitedListHook` retains
precedence; when the hook is unset, variable declaration parsing calls the real list implementation.

The Go oracle is an overlay test under `upstream-oracle/parserlists_oracle_test.go`. At runtime the
verifier writes an overlay manifest into a temporary directory and runs `go test -overlay` with
`-mod=readonly`, `GOWORK=off`, `GOPROXY=off`, `GOSUMDB=off`, and Go 1.27.4. The overlay exposes the
differential test inside `internal/parser` without modifying any upstream file. Set `TSCS_GO1274`
to override the cached Go 1.27.4 executable path.

The C# side compares against the Go output for:

- `IsListElement` for all 26 parsing contexts, both recovery modes, and all 65,536 signed 16-bit
  `Kind` values (52 packed bitmaps).
- `IsListTerminator` for all 26 parsing contexts and all 65,536 signed 16-bit `Kind` values.
- Parser state decisions across 65 real scanner/lookahead states, including declaration modifiers,
  `using` and `await using`, import/export forms, heritage clauses, and type/class member scans.
- `ParsingContextErrors` code, UTF-8 byte range, and formatted English message for every parsing
  context plus the keyword/default/from special cases.
- Real upstream `ParseSourceFile` list facts for source elements, variable declarations, argument
  expressions, and array literal members: ranges, trailing-comma bits, nil versus non-null nodes,
  element counts, kinds, UTF-8 byte offsets, and node flags. Cases include empty lists, elisions,
  comments, non-ASCII source, literals, initializers, trailing commas, and malformed lists whose
  diagnostics must preserve Go code, range, message, order, and recovery. Variable-declaration
  cases enter through the real `ParseVariableDeclarationList` and the default hook fallback.
- Synthetic engine invariants for missing-context failure, recovery boundary decisions, null list
  callback restoration, nested context restoration, missing-list sentinel identity, `ReparseList`
  propagation and ordering, callback indices after reparsing, injected-hook precedence, and
  diagnostic recording without consuming tokens that belong to an active list terminator.
- Exact result storage and isolation for list lengths 0, 1, 4, 5, 16, 17, and 33 through
  `ParseListIndex` and `ParseDelimitedListCore`, plus non-delimited `ParseList`: nil empty slices,
  unique arrays, unchanged element order and identity, exact lengths at inline and pool boundaries,
  non-aliasing after mutating one result, and cleanup after thrown or null-returning callbacks.
- Empty-list allocation budgets for `ParseListIndex`, `ParseList`, and `ParseDelimitedListCore`.
  After warmup, 1024 empty calls must allocate at most 16 bytes per `ParseListIndex` call and at
  most 64 bytes per other call. On .NET 11.0.1 Release, the observed totals were 0 bytes for
  `ParseListIndex` and 32,768 bytes (32 bytes per returned `NodeList`) for each of the other two.

Build the real main project and verify from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/parserlists/ParserListsVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/parserlists/bin/Release/net11.0/ParserListsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Pass `--oracle <path>` if the process is launched from a directory other than the repository root.

`Parser.ParseErrorAtRange` records fileless diagnostics through the shared parser error recorder
using UTF-8 byte ranges and the upstream duplicate-position guard. The verifier compares the
recorded diagnostics against Go for all parsing-context errors, missing-opening-token recovery,
active-terminator abort recovery, and malformed list inputs. It also checks that recording a
diagnostic does not advance a terminator token or leak parsing contexts. The verifier's simple
element callbacks intentionally cover only identifiers, literals, keyword expressions, omissions,
and simple initializers; spread parsing belongs to the expression-parser slice.

`eng/verify/variables` still contains its pre-integration negative assertion expecting the default
`ParseDelimitedList` seam to throw `ParseDelimitedList is not integrated yet`. That verifier is outside
this slice's write scope and now stops at the next unintegrated seam, `ParseAssignmentExpressionOrHigher`.
The parser-lists verifier covers the integrated default path and preserves injected-hook precedence.

## List storage trace and benchmark record

A temporary diagnostic trace (removed before commit) counted list builds during one real
282-input verification pass: 8,814 `ParseListIndex` builds and 26,559 delimited-list builds, or
35,373 total. There were 2,741 empty lists, 20,092 one-element lists, 33,331 lists of at most four
elements (94.23%), and 235 lists above 16 elements (0.66%). This distribution motivates four inline
node slots, a cleared pooled scratch buffer only after the fifth node, and an exact fresh result
array that never aliases scratch storage.

The locked full-corpus benchmark (`eng/bench/parser`, Warmup 2, Batches 5, Iterations 1) matched
282/282 inputs before and after. The default single run recorded:

| Version | Median batch time | Median allocated bytes/batch | Allocated bytes/input | GC gen0/gen1/gen2 |
| --- | ---: | ---: | ---: | ---: |
| Before (`b80b3f7`) | 205.3812 ms | 93,771,488 | 332,523.01 | 6/0/0 |
| Optimized | 202.3284 ms | 86,472,768 | 306,641.02 | 5/0/0 |

The allocation reduction is 7,298,720 bytes per batch (7.78%). To average across host load and
tiered-JIT warmup, five isolated measurement processes per side were also run in alternating order
with Warmup 4 and Batches 9 against the same verified 282-input eligibility set. The median of the
five process medians was 74.962 ms and 92,105,544 bytes/batch before, versus 69.573 ms and
84,973,816 bytes/batch optimized (7.19% lower median time, 7.74% fewer allocated bytes, and Gen0
collections changed from 6 to 5 in every paired run). Observed process medians ranged from 62.270
to 92.230 ms before and 63.820 to 120.060 ms after, so timing is host-load sensitive and the
repeatable evidence is the allocation and Gen0 reduction rather than a fixed wall-clock speedup.
