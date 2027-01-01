# Parser core, expression slice, utility, and kind-decision verification

This verifier compiles the real mainline `TypeScriptCS.Core` sources, including the parser context, identifier/literal, and primary/unary/update/member-expression slices. It exercises the real `Ast.Node`, `NodeFactory`, `CommentRange`, `Scanner`, `ScannerUTF8`, `Kind`, `NodeFlags`, `ScriptKind`, and `LanguageVariant` implementations rather than test doubles.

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
- `ParsePrimaryExpression`, `ParseUnaryExpressionOrHigher`, `ParseUpdateExpression`, `ParseSimpleUnaryExpression`, `ParseLeftHandSideExpressionOrHigher`, member/property/element access, optional-chain flag propagation, non-null expressions, `new`/`new.target`, import meta-property source flags, and `ParseRightSideOfDot`.
- Sixty-five expression statements compared node-for-node against the real upstream Go parser oracle, including `Kind`, UTF-8 `Pos`/`End`, parser flags, unary operator kind, meta-property keyword token, literal text, and token/template flags.
- Explicit `NotSupportedException` boundaries for syntax owned by unintegrated parser slices: binary and expression-list parsing, argument lists, type parsing/type arguments, array/object/function/class/decorated expressions, JSX, template substitutions, JSDoc attachment, and parser/JavaScript diagnostics storage. The resolver in `ParseNewExpressionOrNewDotTarget` still reports the upstream TS1209 diagnostic with UTF-8 source slicing.

The stable parser entry points for the next expression and statement slices are `ParsePrimaryExpression`, `ParseUnaryExpressionOrHigher`, `ParseUpdateExpression`, `ParseSimpleUnaryExpression`, `ParseLeftHandSideExpressionOrHigher`, `ParseMemberExpressionOrHigher`, `ParseMemberExpressionRest`, `ParseCallExpressionRest`, and `TryParseTypeArgumentsInExpression`. `Parser.Binary.cs` can consume the unary/member result and supply `ParseExpressionAllowIn` and `ParseBinaryExpressionRest`; `Parser.Lists.cs` can supply `ParseDelimitedList` and argument lists; `Parser.Modifiers.cs` can supply decorated expressions; and type/JSX/template owners can replace the explicit failure branches without changing these signatures. `ParsePrimaryExpression` and the unary/member chain rely on the existing `Scanner` token/full-start/UTF-8 offset contract and the generated `CoreNodeFactory` signatures already used here.

The upstream parser oracle is generated in a temporary module from `upstream-oracle/main.go` and the read-only upstream source. It uses a cached Go 1.27.4 toolchain when available, with `GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`; the executable path can be overridden with `TSCS_GO1274`.

From the repository root:

```powershell
dotnet build eng/verify/parser/ParserVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/parser/bin/Release/net11.0/ParserVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The verifier writes only disposable build artifacts and a uniquely named temporary Go module, which it removes before exiting.
