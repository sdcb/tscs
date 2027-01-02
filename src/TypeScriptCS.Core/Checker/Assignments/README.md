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

The existing `Checker/Expressions/CheckerDiagnostics.cs` file owns method names
that this slice cannot redeclare in the same partial class. Callers in the
binary-expression slice can integrate these methods without changing their already
computed operand types:

- `CheckAssignmentOperatorEx(left, operator, right, leftType, rightType)` ports
  `checkAssignmentOperator` and can replace the placeholder assignability branch.
- `CheckAssignmentReferenceExpression(expression, invalidMessage, optionalMessage)`
  ports `checkReferenceExpression`.
- `CheckAssignmentBinaryExpression(node, checkMode)` and
  `CheckAssignmentBinaryLikeExpression(left, operatorToken, right, checkMode, errorNode)`
  are complete standalone entries for assignment binary expressions.
- `CheckAssignmentPostfixUnaryExpression(node)`,
  `CheckAssignmentPrefixUnaryExpression(node)`, and
  `CheckAssignmentUpdateExpression(node)` port the `++`/`--` paths.

The preferred integration is to route assignment operators and update expressions
from `CheckExpressionWorker` to these standalone entries while the operator-diagnostic
slice continues to own general binary operators.

## Explicit boundaries

- Destructuring assignments require indexed-access, tuple, rest-type, and
  iterated-type helpers and throw `NotSupportedException`.
- Property and element assignment targets require the property-access checker slice
  and throw `NotSupportedException` before type checking causes a fabricated result.
- Compound property-access writes and exact-optional property head diagnostics throw
  until the property checker supplies write types and mismatch helpers.
- Mixed number/bigint compound operators, unsigned-right-shift bigint diagnostics,
  and other general operator diagnostics owned by `Checker/Expressions` throw
  `NotSupportedException` rather than silently omitting a Go diagnostic.
- Identifier aliases report TS2632 when symbol resolution yields an alias; alias
  target resolution itself remains owned by the checker name-resolution slice.
