# Assignment-expression slice verification

This project references the real `TypeScriptCS.Core` project through an exact `InternalsVisibleTo` grant for assembly `AssignmentVerifier`. It verifies the assignment-expression parser slice against the locked Microsoft TypeScript v7.1.2 Go parser at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7` and checks the resulting AST with real `Scanner`, `NodeFactory`, `Node`, token, list, and modifier-list objects. Its `verify.json` manifest declares the offline upstream and Go requirements for `eng/verify/run.ps1`.

The C# slice in `Parser/Parser.Assignment.cs` ports these upstream functions from `parser.go`:

- `parseExpression`, `parseExpressionAllowIn`, `parseAssignmentExpressionOrHigher`, and `parseAssignmentExpressionOrHigherWorker`.
- `isYieldExpression` and `parseYieldExpression`.
- `parseConditionalExpressionRest`.
- Parenthesized and async arrow-function lookahead, speculative parsing, parameter/body orchestration, simple arrow parsing, and `parseArrowFunctionExpressionBody`.
- `isParenthesizedArrowFunctionExpression`, `nextIsParenthesizedArrowFunctionExpression`, `typeHasArrowFunctionBlockingParseError`, and the related expression-statement helper.

The verifier compares 61 expression cases node by node with the Go oracle. Fifty-six cases run through the parameterless production entry with no injected callbacks, including 50 cases that also retain injected-overload coverage; six typed-parameter or TSX-generic arrow cases are direct-only. Five injected-only cases retain differential coverage where the current Primary slice still rejects inner expression continuations or `<` comparisons. Each snapshot includes numeric kind, UTF-8 byte `Pos`/`End`, `Flags`, token flags, text, operator/child relationships, list ranges, modifier flags, and node identity/parent checks. Cases cover:

- Right-associative assignment, compound and logical assignments, greater-than token rescans, and the left-hand-side assignment guard.
- Conditional-expression precedence, nested conditionals, conditional branches containing assignments, and context-flag transitions for `DisallowInContext`.
- Left-associative comma expressions, mixed assignment/conditional/comma precedence, parenthesized groups, and multi-byte UTF-8 offsets.
- Yield expressions in and out of yield context, line-terminator termination, and `yield*`.
- Simple, nested, async, parenthesized, JSDoc-flagged, and UTF-8 arrow functions; typed, optional, rest, generic, generic-constrained, return-type, and TSX arrow forms; parenthesized-expression fallback after speculative arrow parsing.
- Decorator/await context restoration, arrow disambiguation, async-arrow lookahead, and reset of the failed-speculation cache when source text changes.
- Dependency-free variable declaration initializers (`const`, `let`, compound initializers, assignment and arrow initializers, JSDoc arrows, multiple declarations, and explicit hook precedence).

## Neighboring slice wiring

The default parameterless entry is the production path. `ParseExpression()`, `ParseExpressionAllowIn()`, `ParseAssignmentExpressionOrHigher()`, and their helper entry points call the real mainline operations directly, including `ParseBinaryExpressionOrHigher(OperatorPrecedence)`, `MakeBinaryExpression`, `IsStartOfExpression`, `IsStartOfStatement`, `NextTokenIsIdentifierOrKeywordOrLiteralOnSameLine`, `ParseTypeParameters`, `ParseParametersWorker`, `ParseReturnType`, `ParseModifiersForArrowFunction`, `CreateMissingList`, `IsMissingNodeList`, and `WithJSDoc`. `Parser.Variables.ParseInitializer` uses `ParseAssignmentExpressionOrHigher()` whenever `ParseAssignmentExpressionOrHigherHook` is not supplied, so variable initializers need no test callbacks.

`AssignmentExpressionParseDependencies` remains available only through explicit overloads for verification and targeted neighboring-slice injection. Every callback is required when that overload is selected; there are no success-producing placeholders.

The binary-expression default entry is also dependency-free. The injected binary overload retains the contract used by the binary verifier:

```csharp
internal Node ParseBinaryExpressionOrHigher(
    OperatorPrecedence precedence,
    BinaryExpressionParseDependencies dependencies);

internal Node MakeBinaryExpression(
    Node left,
    Node operatorToken,
    Node right,
    int pos,
    Func<Parser, Node, Node> checkCommonJSModuleIndicator);
```

The explicit overload therefore wires those methods as follows:

```csharp
new AssignmentExpressionParseDependencies(
    (parser, precedence) =>
        parser.ParseBinaryExpressionOrHigher(precedence, binaryDependencies),
    (parser, left, operatorToken, right, pos) =>
        parser.MakeBinaryExpression(
            left,
            operatorToken,
            right,
            pos,
            binaryDependencies.CheckCommonJSModuleIndicator),
    // ...the remaining explicit delegates for neighboring parser slices
);
```

The direct binary entry calls `ParseUnaryExpressionOrHigher()` from `Parser.Primary.cs` and `ParseType()` from `Parser.Types.cs`; the direct arrow path calls the real type-parameter, parameter-list, and return-type parsers. JSX disambiguation uses the real `LanguageVariant.JSX` lookahead and TSX generic-arrow cases. `ParseFunctionBlock` remains an explicit boundary by ownership: the function-block slice is scheduled separately and is not duplicated here. JavaScript syntax checks likewise remain explicit until that neighboring slice is integrated.

## Verification

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/assignment/AssignmentVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/assignment/bin/Release/net11.0/AssignmentVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The verifier creates a uniquely named temporary Go module that uses a `replace` directive pointing at the read-only upstream `tsc` module, runs Go 1.27.4 with `GOPROXY=off`, `GOSUMDB=off`, and `GOWORK=off`, and removes the temporary module afterward. Set `TSCS_GO1274` to override the Go 1.27.4 executable.

The injected verifier adapter intentionally implements only the operand, binary-operator, simple-parameter, and simple-type subsets exercised by the injected cases. Unsupported paths throw `NotSupportedException` when reached. Arrow block bodies, JavaScript syntax diagnostics, and Primary limitations around inner parenthesized continuations remain integration responsibilities of their owning slices.
