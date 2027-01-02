# Checker/ReturnInference

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), derived only from the pinned Go
implementation under `.reference/TypeScript/tsc/internal`.

This slice owns `GetReturnTypeFromBodyForFunctions`, now used by
`Checker/Functions` for unannotated function-declaration return inference.
`CheckFunctionOrMethodDeclaration` resolves the inferred signature at the end of
the body, while `CheckReturnStatement` resolves it before checking a return
expression so a bare self-call observes the same resolved signature that
upstream obtains through `getReturnTypeOfSignature`.

The implementation reuses the existing `FunctionExpressions` return-expression
adapter for arrows and function expressions, contextual return and
literal-widening helpers, return-statement traversal, and `MayReturnNever`;
`Functions.GetFunctionFlags`,
`FunctionHasImplicitReturn`, and `UnwrapReturnType`; shared checker type
widening, literal freshness, union construction, widening diagnostics, and
resolution helpers; and the existing Expressions, Invocation, Identifier,
Flow, Symbols, and Signature slices.

`CheckReturnExpressionForInference` is the single return-expression entry shared
by Functions return checking and body inference. For function declarations it
uses the normal expression cache while preserving un-narrowed type-parameter
identifiers; arrows and function expressions retain the existing
FunctionExpressions adapter. The earlier duplicate type-parameter helper in
Functions is removed.

It ports the synchronous non-generator body of upstream
`getReturnTypeFromBody` and `checkAndAggregateReturnExpressionTypes`. This
includes expression bodies, block bodies, multiple returns in source order,
simple `if`/`switch`/`try`/loop traversal, implicit-endpoint and bare-return
handling, strict-null `undefined` augmentation, contextual `undefined` versus
`void`, primitive subtype-reduced unions, contextual literal preservation,
ordinary call-expression returns, and bare self-call inference to `never`.
Return types are appended only when reference-identical types are not already
present. Bare self-calls cover function declarations, named function
expressions, and unannotated constant or unassigned mutable function/arrow
initializers. Callee types come from the shared Symbols initializer inference
and are published into the shared expression cache, preserving upstream
identity without a local variable-link bridge.

Explicit unsupported boundaries remain for async functions, generators,
promises, `await` unwrapping, and `yield` inference. These paths throw
`NotSupportedException` from this entry rather than returning a fabricated
type. Return unions currently use the shared primitive subtype reducer;
structured subtype reduction reports the existing relation-slice boundary,
and reassigned mutable self-initialized variables use the ordinary expression
path rather than the constant-reference self-call shortcut.

The dedicated offline differential verifier is `eng/verify/checkreturn`, with
assembly identity `CheckReturnVerifier`. Its oracle compiles the pinned Go
checker functions through a temporary overlay and compares type flags, object
flags, literal values and freshness, union constituent order, intrinsic names,
function signatures, AST kinds, and internal UTF-8 byte spans. The current run
passes 165 observations across 40 fixtures, two explicit gap checks, and three
identity/cache checks; see `eng/verify/checkreturn/README.md`.
