# Assignment-expression slice verification

This project compiles the real `TypeScriptCS.Core` sources together with the assignment-expression parser slice. It verifies the implementation against the locked Microsoft TypeScript v7.1.2 Go parser at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7` and checks the resulting AST with real `Scanner`, `NodeFactory`, `Node`, token, list, and modifier-list objects.

The C# slice in `Parser/Parser.Assignment.cs` ports these upstream functions from `parser.go`:

- `parseExpression`, `parseExpressionAllowIn`, `parseAssignmentExpressionOrHigher`, and `parseAssignmentExpressionOrHigherWorker`.
- `isYieldExpression` and `parseYieldExpression`.
- `parseConditionalExpressionRest`.
- Parenthesized and async arrow-function lookahead, speculative parsing, parameter/body orchestration, simple arrow parsing, and `parseArrowFunctionExpressionBody`.
- `isParenthesizedArrowFunctionExpression`, `nextIsParenthesizedArrowFunctionExpression`, `typeHasArrowFunctionBlockingParseError`, and the related expression-statement helper.

The verifier compares 55 expression cases node by node with the Go oracle. Each snapshot includes numeric kind, UTF-8 byte `Pos`/`End`, `Flags`, token flags, text, operator/child relationships, list ranges, modifier flags, and node identity/parent checks. Cases cover:

- Right-associative assignment, compound and logical assignments, greater-than token rescans, and the left-hand-side assignment guard.
- Conditional-expression precedence, nested conditionals, conditional branches containing assignments, and context-flag transitions for `DisallowInContext`.
- Left-associative comma expressions, mixed assignment/conditional/comma precedence, parenthesized groups, and multi-byte UTF-8 offsets.
- Yield expressions in and out of yield context, line-terminator termination, and `yield*`.
- Simple, nested, async, parenthesized, JSDoc-flagged, and UTF-8 arrow functions, parenthesized-expression fallback after speculative arrow parsing, and simple return-type annotations.
- Decorator/await context restoration, arrow disambiguation, async-arrow lookahead, and reset of the failed-speculation cache when source text changes.

## Neighboring slice wiring

`AssignmentExpressionParseDependencies` requires every neighboring parser operation at construction. Missing slices fail explicitly; there are no fallback parsers or success-producing placeholders.

The binary-expression dependency matches the real `Parser.Binary.cs` contract encountered in the adjacent binary slice:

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

Wiring those methods into this slice therefore uses two explicit adapters:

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

Other delegates connect to the parser slices responsible for primary/unary parsing, token-start predicates, type parameters and return types, parameter lists, missing lists, function blocks, arrow modifiers, JSDoc attachment, and JavaScript syntax checks.

## Verification

From the repository root:

```powershell
dotnet build eng/verify/assignment/AssignmentVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/assignment/bin/Release/net11.0/AssignmentVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The verifier creates a uniquely named temporary Go module that uses a `replace` directive pointing at the read-only upstream `tsc` module, runs Go 1.27.4 with `GOPROXY=off`, `GOSUMDB=off`, and `GOWORK=off`, and removes the temporary module afterward. Set `TSCS_GO1274` to override the Go 1.27.4 executable.

The verifier's dependency adapter intentionally implements only the operand, binary-operator, simple-parameter, and simple-type subsets exercised by the cases above. Unsupported paths throw `NotSupportedException` when reached. Arrow block bodies, full parameter/type grammar, call/member/unary operands, `as`/`satisfies`, eager JavaScript JSDoc parsing, and JavaScript syntax diagnostics remain integration responsibilities of the adjacent parser slices.
