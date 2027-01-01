# Parser member-expression verification

This verifier compiles the real `TypeScriptCS.Core` project and compares the production left-hand-side expression path with the read-only Microsoft TypeScript v7.1.2 Go parser at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

All member, element, call, argument-list, type-argument, template, and optional-chain parsing now lives in the mainline `Parser.Primary`, `Parser.Templates`, `Parser.Types`, and `NodeParsing` slices. `Parser/Parser.Members.cs` contains only the dedicated `[assembly: InternalsVisibleTo("MembersVerifier")]` declaration and no production methods or dependency bridges.

The verifier project has the unique assembly identity `MembersVerifier`, matching its directory name, uses a `ProjectReference` to `TypeScriptCS.Core`, and does not borrow any other verifier identity. It provides `verify.json` for the unified verification runner with the upstream `internal` mode and required Go files.

Every case calls `ParseLeftHandSideExpressionOrHigher()` on the C# side and `parseLeftHandSideExpressionOrHigher()` on the Go side. The Go oracle uses a read-only temporary overlay and snapshots the recovered AST, full parser/scanner state, parser diagnostics, and JavaScript diagnostics. Comparisons cover:

- Complete AST structure, UTF-8 byte ranges, node flags, token/template flags, parent identity, list ranges, parser/scanner state, identifier/node/text counters, and recovered trees for diagnostic cases.
- Ordered production parse diagnostics (`Parser.ParseDiagnostics`) compared with Go `p.diagnostics`: every code, UTF-8 start, and UTF-8 end must match, including empty diagnostic lists and deduplication.
- Property and private-name access, Unicode identifiers and escapes, line breaks around `.`, element expressions with binary/conditional/comma operands, context clearing, and non-null assertions.
- Optional property, element, call, tagged-template, and type-argument chains, including flag propagation through multiple non-null expressions.
- Speculative type-argument parsing, empty and nested type arguments, `<<`/`>>` rescans, rewind state and discarded factory counts, JavaScript skipping, and type arguments absorbed by calls, `new` expressions, and tagged templates.
- Argument lists with literals, assignments, binary and conditional expressions, spreads, omitted elements, trailing commas, nested calls, UTF-8 text, and diagnostic recovery.
- Untagged and tagged template expressions with multiple substitutions, nested templates, optional chains, generic tags, and member/call expressions inside substitutions.
- JavaScript-only diagnostics, including the TS8013 non-null assertion in `a!` JavaScript: the Go `jsDiagnostics` expectation is checked against the production source-file `JSDiagnostics()` channel, while the direct expression parse must keep parse diagnostics empty and `HasParseError` cleared.

The current suite performs 92 Go-oracle comparisons: 78 cases with no upstream diagnostics and 14 diagnostic cases (13 parse-diagnostic cases plus 1 JavaScript-only diagnostic case). Every case compares the recovered AST, full parser state, and ordered production parse diagnostics against Go, and every JavaScript-only diagnostic also checks the separate source-file JS diagnostic channel. There are no known-gap, unsupported, or skipped classifications.

## Running

From the repository root, with the read-only upstream mirrored at `.reference/TypeScript/tsc/internal`:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/members/MembersVerifier.csproj -c Release -m:1 -nr:false
dotnet exec eng/verify/members/bin/Release/net11.0/MembersVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The directory also provides `verify.json` for the repository runner:

```powershell
pwsh eng/verify/run.ps1 -Name members -UpstreamRoot .reference/TypeScript/tsc/internal
```

The Go oracle is invoked with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`; nothing is written to the upstream tree. Set `TSCS_GO1274` to an explicit Go 1.27.4 executable path if needed.
