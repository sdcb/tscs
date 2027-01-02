<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: documents the TypeScriptCS function-expression slice.
-->

# Checker/FunctionExpressions

This directory ports the synchronous function-expression and arrow-function
contextual typing, generic type-parameter checking, and return-inference path from
`.reference/TypeScript/tsc/internal/checker/checker.go`,
`.reference/TypeScript/tsc/internal/checker/relater.go`, and
`.reference/TypeScript/tsc/internal/ast/functionflags.go` at TypeScript
`v7.1.2` (`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

The slice is a `partial class Checker` addition. It reuses the existing
Checker/Functions, Checker/Symbols, Checker/Signatures, Checker/ObjectLiterals,
Checker/TypeNodes, Checker/Expressions, Checker/Flow, Checker/Relations,
Checker/Diagnostics, Checker/Grammar, and Binder implementations instead of
defining duplicate type, symbol, signature, contextual-type, or return-check
methods.

## Function map

`Checker.FunctionExpressions.cs` ports the function-expression-specific logic:

- `isContextSensitive`, `isContextSensitiveFunctionLikeDeclaration`,
  `hasContextSensitiveReturnExpression`, and
  `hasContextSensitiveYieldExpression` for function expressions and arrows as
  `IsContextSensitiveFunctionExpression`.
- `checkFunctionExpressionOrObjectLiteralMethod` as
  `CheckFunctionExpressionOrObjectLiteralMethod` for the `FunctionExpression`
  and `ArrowFunction` kinds.
- `contextuallyCheckFunctionExpressionOrObjectLiteralMethod`, including the
  double `ContextChecked` guard, call-signature lookup, contextual or
  non-contextual parameter assignment, and contextual return inference.
- `checkTypeParameters`, `checkTypeParameter`, and
  `checkTypeParametersNotReferenced` for function-expression and arrow-function
  type parameters as `CheckFunctionExpressionTypeParameters`,
  `CheckFunctionExpressionTypeParameter`, and
  `CheckFunctionExpressionTypeParametersNotReferenced`. Declaration-backed
  constraints and defaults are resolved through TypeNodes and cached on the real
  `TypeParameter`, preserving declaration order, duplicate/required-after-default
  diagnostics, forward-reference checks, reserved-name diagnostics, circular
  constraint/default checks, and default-to-constraint assignability checks.

`Checker.ContextualSignatures.cs` ports:

- `getContextualSignature`, `getContextualCallSignature`,
  `getIntersectedSignatures`, and `compareSignaturesIdentical`.
  Generic signature comparison maps source type parameters to target type
  parameters, compares constraints and defaults, and erases source type
  parameters for the parameter comparison.
- `assignContextualParameterTypes`, `assignNonContextualParameterTypes`,
  `assignParameterType`, optional/default parameter handling, and contextual
  rest assignment.
- `getContextualReturnType`, `getContextualTypeForReturnExpression`, and
  `getWidenedLiteralLikeTypeForContextualReturnTypeIfNeeded`.
- `GetFunctionExpressionReturnTypeOfSignature` is the sole return-type bridge:
  it delegates explicit, target, and non-union paths to
  `Symbols.GetReturnTypeOfSignature`, adding body inference and union
  contextual-signature reduction where the shared slice still throws.

`Checker.ReturnExpressions.cs` ports:

- `getReturnTypeFromBody`, `checkAndAggregateReturnExpressionTypes`,
  `mayReturnNever`, and `checkFunctionExpressionOrObjectLiteralMethodDeferred`.
- Identifier return resolution through Symbols and Flow, plus narrow adapters
  for parenthesized expressions and nested arrows/functions. Literal, unary,
  conditional, binary, typeof, non-null, and template return expressions go
  through the existing Expression slice.

The following shared mainline methods are called directly rather than
redeclared here:

- Checker/Functions: `GetFunctionFlags`, `UnwrapReturnType`,
  `CheckReturnExpression`, `CheckAllCodePathsInNonVoidFunctionReturnOrThrow`,
  `FunctionHasImplicitReturn`, and `IsUnwrappedReturnTypeUndefinedVoidOrAny`.
- Checker/Signatures: `GetParameterCount`, `GetMinArgumentCount`,
  `HasEffectiveRestParameter`, `IsMatchingSignature`, `IsAritySmaller`,
  `GetTypeAtPosition`, `TryGetTypeAtPosition`, `GetRestTypeAtPosition`, and
  `GetEffectiveRestType`.
- Checker/ObjectLiterals: `GetApparentTypeOfContextualType` and
  `InstantiateContextualTypeForObjectLiteral`.
- Checker/Symbols.ReturnTypes: `GetReturnTypeOfSignature` for explicit,
  annotation, target, and non-body cases, plus
  `IsResolvingReturnTypeOfSignature`.
- Checker/Expressions: `CheckExpression`, `GetWidenedLiteralLikeTypeForContextualType`,
  and the primitive subtype-union reducer used by composite contextual returns.

Declaration-backed type-parameter constraints and defaults are resolved and
cached on the real `TypeParameter` identities inside this slice. The shared
`Types/TypeParameters.cs` API on this branch consumes pre-resolved fields and
still rejects declaration-backed defaults; unsupported constraint or default
type-node families continue to fail explicitly through TypeNodes. Upstream
`checkNodeDeferred` for a type parameter under a function expression or arrow is
a no-op (variance checks apply only to class, interface, and type-alias type
parameters), so this slice does not enqueue those no-op deferred nodes.

The observable implementation preserves TypeScript's fresh/regular literal
distinction, union reduction order, signature flags, minimum argument counts,
parameter identity, checker link reuse, diagnostic ordering, and AST UTF-8
positions. The Go/C# verifier compares flags, object flags, literal freshness,
signature structure, inferred returns, diagnostics, and spans.

## Wiring into Checker/Expressions

`Checker/Expressions/LiteralExpressions.cs` now dispatches both expression
kinds through the real worker:

```csharp
case Kind.FunctionExpression:
case Kind.ArrowFunction:
    return CheckFunctionExpressionOrObjectLiteralMethod(node, checkMode);
```

`CheckFunctionExpressionWithContextualType` remains an internal verification
adapter that pushes the real contextual-type stack and ORs
`CheckMode.Contextual`. Mainline `CheckExpressionWithContextualType` also enters
the wired `CheckExpressionWorker` path and is exercised directly for callback
contextual typing.

When `GetContextualType` in `Checker/Expressions/TemplatesAndContext.cs` is
extended, add the upstream parent cases:

```csharp
case Kind.ArrowFunction:
case Kind.ReturnStatement:
    return GetContextualTypeForReturnExpression(node, contextFlags);
```

As a bridge, `GetFunctionExpressionApparentTypeOfContextualType` first calls the
shared `ObjectLiterals.GetApparentTypeOfContextualType`. Only when that returns
null for an arrow body or return expression, it resolves the parent function's
contextual return type, pushes it onto the real contextual-type stack, and calls
the shared method again.

## Explicitly unported branches

These branches fail with `NotSupportedException` (or the existing slice's
explicit unsupported exception) rather than returning fabricated types:

- Object-literal methods and object-method contextual typing. Only
  `FunctionExpression` and `ArrowFunction` nodes are accepted.
- Named function-expression collision diagnostics;
  `checkCollisionsForDeclarationName` needs the surrounding program and
  diagnostic slices. Unnamed function expressions are supported.
- JSDoc `FullSignature` handling for function expressions and arrows.
- Inferential `CheckMode.Inferential` parameter inference, the generic
  `InferenceContext` stack, and intersection of multiple identical generic call
  signatures. Direct non-inferential contextual signatures and union signatures
  over matching non-generic or generic parameters are supported.
- Async functions, generators, promises, `await` unwrapping, yield inference,
  and the async/generator contextual-filter branches. These checks flow through
  the shared Functions return helpers and fail explicitly.
- Call-argument, object-literal element, array-literal element, and JSX
  contexts when their owning slices have not pushed a contextual type onto the
  real contextual-type stack. Initializer, return-expression, conditional,
  binary, assertion, satisfies, parenthesized, and explicitly pushed contexts
  use the shared ObjectLiterals and Expressions paths.
- Complete call-expression checking with a function-typed callback argument.
  The callback itself is contextually checked through
  `CheckExpressionWithContextualType`, but applicability then compares two
  function object types and reaches the explicit
  `Relater.SignaturesRelatedTo` unsupported boundary. This verifier asserts that
  boundary directly.
- Binding-pattern parameters, variadic tuple rest slicing, and `AnyArrayType`
  initialization when it was never created by a surrounding checker context.
  Fixed/indexed rest positions use the shared Signatures helpers directly.
- Subtype reduction of composite contextual-signature returns beyond the
  primitive-union path reused from Checker/Expressions.
- Call-expression return aggregation, recursion/never-return inference through
  bare recursive calls, and function bodies requiring
  `CheckMode.SkipContextSensitive` return-only types when `AnyFunctionType` has
  not been initialized.
- The shared `Functions.CheckAllCodePathsInNonVoidFunctionReturnOrThrow`
  explicitly rejects the `NoImplicitReturns` inferred-return branch; annotated
  returns reuse its complete supported path.
- Full `CheckSourceFile` completion for function expressions. The old
  SourceChecking `CheckDeferredNode` still rejects every queued deferred node,
  and its statement dispatcher does not yet handle `ReturnStatement` in block
  bodies. Mainline `CheckExpression`/`CheckExpressionWithContextualType` and
  direct deferred return diagnostics are implemented and verified.
- The Symbols slice's older `IsContextSensitive` placeholder remains untouched
  because of the directory write boundary. Function-expression callers use
  `IsContextSensitiveFunctionExpression`; annotated parameter symbols are
  resolved once through `GetWidenedTypeForVariableLikeDeclaration` before the
  shared `GetTypeAtPosition` and `GetMinArgumentCount` helpers are called on an
  arrow signature.
- Constructors, accessors, enums, mapped types, and JS-specific full-signature
  behavior remain in their owning checker slices.

## Verification

The dedicated verifier is `eng/verify/checkarrow` with assembly identity
`CheckArrowVerifier`. It runs real parsed and bound source through both this
slice and the pinned Go checker in a temporary overlay and asserts exact
observation equality. See `eng/verify/checkarrow/README.md`.
