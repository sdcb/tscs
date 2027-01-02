# Checker/Expressions

Apache-2.0 modifications: this package ports expression checking from
`microsoft/TypeScript` v7.1.2 commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`tsc/internal/checker/checker.go` and related checker helpers.

The package owns primitive, literal, unary, update, conditional, `typeof`,
non-null, template, binary, contextual, identifier, property-access, and
element-access expression dispatch. `CheckExpressionWorker` delegates
`PropertyAccessExpression` to `Checker/PropertyAccess`
`CheckPropertyAccessExpression(node, checkMode, writeOnly: false)` and
`ElementAccessExpression` to `CheckIndexedAccess(node, checkMode)`, matching
Go's worker order and check-mode propagation. It uses the shared parsed AST,
binder flow nodes, Program, NameResolution, Symbols, Diagnostics, Types, and
Relations implementations rather than parallel caches.
`CommonExpressions.cs` connects the existing `Checker/Assignments` slice to
production dispatch: assignment-operator branches call `CheckAssignmentOperatorEx`,
postfix updates delegate to `CheckAssignmentPostfixUnaryExpression`, and
`CheckReferenceExpression` delegates to `CheckAssignmentReferenceExpression` so
prefix and postfix update paths share the `Checker/Assignments` Go logic.

`IdentifierExpressions.cs` ports the source identifier path from `GetResolvedSymbol`
through real symbol types. It preserves assignment-target validation, readonly
constant diagnostics, undeclared-name reporting through `TS2304`, assignment and
branch flow over primitive and literal unions, uninitialized-variable `TS2454`
reporting, optionality, and repeated type identity. Flow evaluation, assignment
reduction, compound-like assignment detection, and assignment-target kinds are
delegated to the shared `Checker/Flow` implementation.

The following dependencies remain outside this slice and throw
`NotSupportedException` when reached instead of returning an approximate or
implicit `any` type:

- the flow capabilities explicitly blocked by `Checker/Flow`, including loops,
  call effects, switch clauses, and array mutation/evolving arrays;
- control flow across function, closure, or module boundaries;
- automatic/evolving array typing for unannotated uninitialized variables;
- alias resolution, deprecation suggestions, linked alias reference tracking,
  and binding-element or context-sensitive parameter narrowing;
- generic or instantiable reference-constraint substitution;
- implicit `arguments` typing and readonly `Object.defineProperty` analysis.

`eng/verify/checkidentifier` verifies this slice against a real Go compiler
oracle; `eng/verify/literaltypes` continues to verify the primitive expression
and literal-type behavior in the same package.
