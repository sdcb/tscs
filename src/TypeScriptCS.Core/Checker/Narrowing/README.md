# Checker narrowing slice

Source: microsoft/TypeScript v7.1.2, commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`.reference/TypeScript/tsc/internal/checker/flow.go` and `checker/checker.go`.
Apache-2.0 modifications for TypeScriptCS.

This slice ports the initial type-fact and condition-narrowing functions used for
`typeof` guards, truthiness and falsiness, literal equality, null checks, and
primitive/literal/union types. It reuses the production `Checker/Types` type
factory, union and intersection construction, primitive facts, non-nullable
filtering, and `Checker/Expressions` expression typing instead of duplicating
those facilities.

Implemented entry points include:

- `GetAdjustedTypeWithFacts`, with upstream recursion/order for strict nullable
  filtering;
- `NarrowType` dispatch for identifiers, keywords, accesses, parentheses,
  non-null/satisfies wrappers, prefix `!`, and binary conditions, including
  aliased conditional identifier inlining for up to five constant-reference levels;
- `IsConstantReference` and `IsSomeSymbolAssigned` for constant variables,
  unassigned parameters and mutable locals, function expressions, readonly access
  expressions, and binding-pattern references;
- `NarrowTypeByAssertion`, `NarrowTypeByOptionality`, and
  `NarrowTypeByTruthiness`;
- `NarrowTypeByBinaryExpression`, `NarrowTypeByEquality`,
  `NarrowTypeByBooleanComparison`, and
  `NarrowTypeByOptionalChainContainment`;
- `NarrowTypeByTypeof`, `NarrowTypeByLiteralExpression`,
  `NarrowTypeByTypeName`, and `NarrowTypeByTypeFacts`;
- reference candidates, symbol-link identifier matching, direct property/element
  reference matching, and optional-chain reference containment.

Type identity, fresh/regular literal links, union ordering, object-flag side
effects, and type allocation order are preserved for the supported domain.

The following upstream dependencies are intentionally outside this slice and
fail explicitly when reached rather than returning an approximate type:

- call/type-predicate narrowing and effects signatures;
- discriminant property narrowing over structured object unions;
- constructor, `instanceof`, `in`, private-identifier, and switch narrowing;
- `GetNarrowedType` and assertion/predicate-derived narrowing;
- global `Function`, `NonNullable`, empty-object, and unknown-like union types;
- general relation, signature, template-literal, enum-symbol, and constraint
  resolution.
