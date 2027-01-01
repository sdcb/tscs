# Parser list engine verification

This verifier exercises `src/TypeScriptCS.Core/Parser/Parser.Lists.cs` against the read-only
microsoft/TypeScript v7.1.2 Go parser at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. It compiles the real `TypeScriptCS.Core` sources with
`Program.cs`; it does not use parser stubs or a mocked node factory.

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
