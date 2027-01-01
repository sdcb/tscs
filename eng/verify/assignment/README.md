# Assignment-expression slice verification

This project compiles the real `TypeScriptCS.Core` sources together with the assignment-expression parser slice. It verifies the implementation against the locked Microsoft TypeScript v7.1.2 Go parser at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7` and checks the resulting AST with real `Scanner`, `NodeFactory`, `Node`, token, list, and modifier-list objects.

The C# slice in `Parser/Parser.Assignment.cs` ports these upstream functions from `parser.go`:

- `parseExpression`, `parseExpressionAllowIn`, `parseAssignmentExpressionOrHigher`, and `parseAssignmentExpressionOrHigherWorker`.
- `isYieldExpression` and `parseYieldExpression`.
- `parseConditionalExpressionRest`.
- Parenthesized and async arrow-function lookahead, speculative parsing, parameter/body orchestration, simple arrow parsing, and `parseArrowFunctionExpressionBody`.
- `isParenthesizedArrowFunctionExpression`, `nextIsParenthesizedArrowFunctionExpression`, `typeHasArrowFunctionBlockingParseError`, and the related expression-statement helper.

The verifier compares 55 expression cases node by node with the Go oracle. Thirty-seven cases also run through the parameterless production entry with no injected callbacks; the remaining cases use the explicit dependency overload to cover parenthesized parameter and type flows while their neighboring slices remain outside this tree. Each snapshot includes numeric kind, UTF-8 byte `Pos`/`End`, `Flags`, token flags, text, operator/child relationships, list ranges, modifier flags, and node identity/parent checks. Cases cover:

- Right-associative assignment, compound and logical assignments, greater-than token rescans, and the left-hand-side assignment guard.
- Conditional-expression precedence, nested conditionals, conditional branches containing assignments, and context-flag transitions for `DisallowInContext`.
- Left-associative comma expressions, mixed assignment/conditional/comma precedence, parenthesized groups, and multi-byte UTF-8 offsets.
- Yield expressions in and out of yield context, line-terminator termination, and `yield*`.
- Simple, nested, async, parenthesized, JSDoc-flagged, and UTF-8 arrow functions, parenthesized-expression fallback after speculative arrow parsing, and simple return-type annotations.
- Decorator/await context restoration, arrow disambiguation, async-arrow lookahead, and reset of the failed-speculation cache when source text changes.
- Dependency-free variable declaration initializers (`const`, `let`, compound initializers, assignment and arrow initializers, JSDoc arrows, multiple declarations, and explicit hook precedence).

## Neighboring slice wiring

The default parameterless entry is the production path. `ParseExpression()`, `ParseExpressionAllowIn()`, `ParseAssignmentExpressionOrHigher()`, and their helper entry points call the real mainline operations directly, including `ParseBinaryExpressionOrHigher(OperatorPrecedence)`, `MakeBinaryExpression`, `IsStartOfExpression`, `IsStartOfStatement`, `NextTokenIsIdentifier`, `ParseModifiersForArrowFunction`, `CreateMissingList`, `IsMissingNodeList`, and `WithJSDoc`. `Parser.Variables.ParseInitializer` uses `ParseAssignmentExpressionOrHigher()` whenever `ParseAssignmentExpressionOrHigherHook` is not supplied, so variable initializers need no test callbacks.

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

The adjacent `Parser.Primary.cs` slice exposes `internal Node ParseUnaryExpressionOrHigher()`. That file is not yet present on the mainline used by this worktree, so the direct binary entry retains the existing ordinary-operand bridge and explicitly rejects unary, parenthesized, member, call, and update forms. Direct arrow parsing likewise bounds unintegrated type-parameter, parameter, return-type, block-body, and JavaScript-syntax operations with explicit `NotSupportedException` paths rather than duplicating those slices.

## Verification

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/assignment/AssignmentVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/assignment/bin/Release/net11.0/AssignmentVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The verifier creates a uniquely named temporary Go module that uses a `replace` directive pointing at the read-only upstream `tsc` module, runs Go 1.27.4 with `GOPROXY=off`, `GOSUMDB=off`, and `GOWORK=off`, and removes the temporary module afterward. Set `TSCS_GO1274` to override the Go 1.27.4 executable.

The injected verifier adapter intentionally implements only the operand, binary-operator, simple-parameter, and simple-type subsets exercised by the injected cases. Unsupported paths throw `NotSupportedException` when reached. Arrow block bodies, full parameter/type grammar, call/member/unary operands, `as`/`satisfies`, eager JavaScript JSDoc parsing, and JavaScript syntax diagnostics remain integration responsibilities of the adjacent parser slices.
