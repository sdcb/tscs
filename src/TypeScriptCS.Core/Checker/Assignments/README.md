# Checker/Assignments

Apache-2.0 modifications: this slice is an independent C# migration of the assignment
checking functions in Microsoft TypeScript v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), sourced only from
`.reference/TypeScript/tsc/internal/checker/checker.go` and
`.reference/TypeScript/tsc/internal/checker/relater.go`.

`Checker.Assignments.cs` ports `checkReferenceExpression`,
`checkAssignmentOperator`, the assignment branches of `checkBinaryLikeExpression`,
and the increment/decrement paths of prefix and postfix unary checking. Identifier
targets run the real assignment guard from `checkIdentifier` before reusing
`CheckExpressionEx`, including symbol flags, constant/read-only diagnostics, and
Flow narrowing. Assignability and TS2322 chains reuse
`CheckTypeAssignableToAndOptionallyElaborate` and the shared relation diagnostic
formatter.

## Integration entry points

`Checker/Expressions/CommonExpressions.cs` routes production assignment checking
through this slice while preserving Go's `checkBinaryLikeExpression` order:

- every assignment-operator branch in `CheckBinaryLikeExpression` calls
  `CheckAssignmentOperatorEx(left, operator, right, leftType, rightType)`, which
  ports `checkAssignmentOperator` and reuses the shared relation elaboration.
- `CheckPostfixUnaryExpression` delegates to `CheckAssignmentPostfixUnaryExpression(node)`.
- `Checker/Expressions/CheckerDiagnostics.cs` routes `CheckReferenceExpression` to
  `CheckAssignmentReferenceExpression(expression, invalidMessage, optionalMessage)`, so
  the prefix and postfix update paths share the Go reference validation.
- destructuring assignments remain an explicit `NotSupportedException` boundary before
  operand checking.

`CheckAssignmentBinaryExpression(node, checkMode)` and
`CheckAssignmentBinaryLikeExpression(left, operatorToken, right, checkMode, errorNode)`
remain standalone entries for the differential verifier. `CheckAssignmentPrefixUnaryExpression`
and `CheckAssignmentUpdateExpression` expose the remaining direct update entry points.

## Explicit boundaries

- Destructuring assignments require indexed-access, tuple, rest-type, and
  iterated-type helpers and throw `NotSupportedException`.
- Property and element assignment targets require the property-access checker slice
  and throw `NotSupportedException` before type checking causes a fabricated result.
- Compound property-access writes and exact-optional property head diagnostics throw
  until the property checker supplies write types and mismatch helpers.
- In the standalone `CheckAssignmentBinaryLikeExpression` entry, mixed number/bigint
  compound operators, unsigned-right-shift bigint diagnostics, and other general
  operator diagnostics owned by `Checker/Expressions` throw `NotSupportedException`
  rather than silently omitting a Go diagnostic. Production dispatch keeps those
  diagnostics in `CommonExpressions.CheckBinaryLikeExpression`, which calls
  `CheckAssignmentOperatorEx` after computing the shared result type.
- Identifier aliases report TS2632 when symbol resolution yields an alias; alias
  target resolution itself remains owned by the checker name-resolution slice.
