# Parser context, utility, and kind-decision verification

This verifier compiles the real mainline `TypeScriptCS.Core` sources together with `Parser/Types.cs`, `Parser/Utilities.cs`, and the parser context/decision slice. It exercises the real `Ast.Node`, `NodeFactory`, `CommentRange`, `Scanner`, `ScannerUTF8`, `Kind`, `NodeFlags`, `ScriptKind`, and `LanguageVariant` implementations rather than test doubles.

The verifier parses upstream declarations, extracts the selected Go methods and functions into a temporary Go oracle, and compares:

- All `ParseFlags` values and bit composition.
- All 26 parsing contexts, `ParsingContext.Count`, and each `ParsingContexts` bit.
- Kind-only parser helpers and token decisions for every signed 16-bit `Kind` value, including the historical `ParserUtilities` token helpers.
- `GetLanguageVariant`, `IsJavaScript`, and `IsJSDocLikeText`, including UTF-8 byte semantics.
- Identifier context combinations for Yield and Await.
- Update-expression behavior for both language variants.
- The five parser context flags, setting/clearing flags, and `DoInContext` restoration across all 32 relevant flag combinations.
- `GetJSDocCommentRanges` with real comment scanning, trailing-before-leading ordering, list reuse, JSDoc filtering, node-end boundaries, and non-ASCII UTF-8 byte offsets.
- Parser initialization, UTF-8 scanner positioning, token advancement, mark/rewind/lookahead, JSDoc scanner flags, token-node creation, finish-node ranges/flags, and child-parent assignment.
- Identifier, keyword-expression, and literal nodes against real AST leaves produced by the locked upstream Go parser under Go 1.27.4, including numeric/string/template token flags and multi-byte UTF-8 offsets.

The upstream parser oracle is generated in a temporary module from `upstream-oracle/main.go` and the read-only upstream source. It uses a cached Go 1.27.4 toolchain when available, with `GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`; the executable path can be overridden with `TSCS_GO1274`.

From the repository root:

```powershell
dotnet build eng/verify/parser/ParserVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/parser/bin/Release/net11.0/ParserVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The verifier writes only disposable build artifacts and a uniquely named temporary Go module, which it removes before exiting.
