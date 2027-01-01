# Template parser verification

Derived from microsoft/TypeScript v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), `internal/parser/parser.go`. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.

`TemplatesVerifier.csproj` compiles the real `TypeScriptCS.Core` sources together with this verifier. It drives `Parser/Parser.Templates.cs` through the mainline `Scanner`, `NodeFactory`, parser state helpers, and `FinishNode` parenting, including the existing binary-expression slice for interpolation expressions.

The verifier uses three explicit integration seams:

- `ParseExpressionAllowInHook` supplies each interpolation expression and must implement upstream `parseExpressionAllowIn` semantics.
- `ParseTypeHook` supplies each template literal type interpolation.
- `CheckJSSyntaxHook` receives a finished tagged-template node before `ParseTaggedTemplateRest` returns.

A missing seam throws `NotSupportedException` at the operation that needs it. `ParseType` returning null also fails explicitly. The direct checks cover those failures and confirm that callbacks run only after the relevant nodes are built and parented.

The Go oracle directly imports the locked upstream parser and returns extracted syntax subtrees wrapped with names such as `const __template_probe = ...` or `type __template_probe = ...`. For every node it records kind, UTF-8 byte range, node flags, token flags, template flags, text, raw text, parent index, ordered children, and template/type-argument `NodeList` ranges. It also returns every parser diagnostic in source order with its code, UTF-8 byte range, and formatted English message. The C# projection and diagnostics are compared without suppressing differences; oracle ranges are adjusted by the wrapper prefix width.

Coverage includes:

- `ParseTemplateExpression`, `ParseTemplateHead`, `ParseTemplateSpans`, `ParseTemplateSpan`, `GetTemplateLiteralRawText`, `ParseLiteralOfTemplateSpan`, and `ParseTemplateMiddleOrTail`.
- `ParseTemplateType`, `ParseTemplateTypeSpans`, and `ParseTemplateTypeSpan`.
- `ParseTaggedTemplateRest` for no-substitution templates, template expressions, optional tagged templates, JavaScript/JSX script kinds, and tagged templates with type arguments absorbed from `ExpressionWithTypeArguments`.
- `UnparseExpressionWithTypeArguments` parent reassignment and preservation of the factory/lists/node identities inside the final AST.
- Empty and multiple spans, nested templates, comments and leading/trailing trivia, comma and binary interpolation expressions, `DisallowInContext` restoration around `parseExpressionAllowIn`, CRLF cooked-versus-raw text, multi-byte UTF-8 byte offsets, escape flags, invalid escapes permitted in tagged templates, and node/list ranges.
- Real parser diagnostic recording for untagged invalid escapes and missing interpolation braces: diagnostic code, UTF-8 range, message, order, preserved invalid-escape flags, synthetic recovery tails, unchanged offending tokens, continuation to EOF, and combined scanner-plus-parser diagnostics.

The verifier's expression and type callbacks are intentionally narrow test collaborators: they cover identifiers, literals, nested templates, unary/prefix and parenthesized expressions, binary operators, and keyword/reference template types. They do not replace the future production expression, primary-expression, type, or member-expression slices. The production slice also does not own speculative type-argument parsing or the `parseMemberExpressionRest` dispatch that invokes `ParseTaggedTemplateRest`; those integration points remain with the member-expression slice.

From the repository root:

```powershell
$env:GOTOOLCHAIN = "go1.27.4"
$env:GOWORK = "off"
$env:GOPROXY = "off"

dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/templates/TemplatesVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/templates/bin/Release/net11.0/TemplatesVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The Go oracle is created in an ignored `.scratch/verify-templates-*` directory and removed before the verifier exits. A successful run reports `PASS` after all differential source cases and the direct C# checks pass.
