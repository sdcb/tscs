# Checker/ThisExpressions

Apache-2.0 modifications: this package ports the `this` and `super` expression
slice from `microsoft/TypeScript` v7.1.2 Go, commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. The authoritative source files are
`.reference/TypeScript/tsc/internal/checker/checker.go`,
`.reference/TypeScript/tsc/internal/checker/utilities.go`, and
`.reference/TypeScript/tsc/internal/checker/flow.go`.

`Checker.ThisExpressions.cs` ports `checkThisExpression` and
`checkSuperExpression` together with their directly shared helpers:
`tryGetThisTypeAt`, `TryGetThisTypeAtEx`, `tryGetThisTypeAtEx`,
`getContextualThisParameterType`, `getSuperContainer`,
`getThisTypeOfObjectLiteralFromContextualType`, `getThisTypeFromContextualType`,
`getThisTypeArgument`, `checkThisBeforeSuper`,
`checkThisInStaticClassFieldInitializerInDecoratedClass`,
`isInConstructorArgumentInitializer`, and reparsed-node lookup. The exported
`TryGetThisTypeAtEx` entry applies the same JSDoc/reparsed guard as Go before
resolving function, class, and source-file `this` types.

The implementation consumes the shared binder `GetThisContainer`, grammar
parameter-initializer and decorator predicates, class checking declared/base
types and `classDeclarationExtendsNull`, module block-scope traversal,
contextual-signature helpers, diagnostics, and type instantiation. It does not
create a parallel class-type or symbol cache.

`isPostSuperFlowNode` and its worker preserve Go's shared-flow cache, branch
label, loop label, reduce-label, call detection, and unreachable-path rules
using the shared `FlowState` and `Checker/Flow` branch-label reduction. For
ordinary `this` type queries, flow nodes that cannot inspect or narrow `this`
(unrelated conditions, plain calls, array mutations) leave the declared type
unchanged and are bypassed; queries whose conditions or assignments mention
`this` delegate to the shared flow evaluator. Base-slice limits that remain
explicit `NotSupportedException` boundaries include assertion-call predicates,
call-expression narrowing, and type facts on instantiable `this` types.

`eng/verify/checkthis` verifies the slice with 50 Go differential cases covering
class/static/field/constructor `this`, arrows and explicit `this` parameters,
module/script/enum/computed names, derived constructors before and after
`super()`, instance/static/object-literal/outside/constructor-argument `super`,
related diagnostics, contextual `this` parameters, assignment-history `this`
contexts, and source-checking integration. It also verifies one explicit
dependency boundary: context-free object-literal method return inference remains
owned by `Checker/ObjectLiterals`, so recursive contextual `this` resolution
fails with a targeted `NotSupportedException` instead of overflowing the stack.
