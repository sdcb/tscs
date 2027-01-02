# Checker/ObjectLiterals

Apache-2.0 modifications: this directory ports object-literal type checking
from the pinned Microsoft TypeScript v7.1.2 Go compiler
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The upstream source is
`.reference/TypeScript/tsc/internal/checker/checker.go`,
`grammarchecks.go`, `utilities.go`, `types.go`, and `relater.go`.

The implementation extends the existing checker partial class over the real AST,
binder symbols, `Checker/ObjectTypes`, `Checker/Expressions`, and
`Checker/Relations` contracts. It does not introduce substitute type models.

- `Checker.ObjectLiterals.cs` ports `checkObjectLiteral`,
  `checkPropertyAssignment`, `checkShorthandPropertyAssignment`,
  `checkExpressionForMutableLocation`, `hasDefaultValue`, the supported
  contextual-type element lookup, and `checkGrammarObjectLiteralExpression`.
  Object flags, readonly `as const` properties, computed names, optional
  defaults, property declaration copying, symbol target links, and insertion
  order follow the Go implementation. Scalar initializers run through the real
  `CheckExpressionEx` pipeline, which also dispatches nested object literals,
  arrays, omitted expressions, and const assertions. Object literals therefore
  have no local recursive dispatch path; `CheckExpressionWorker` in
  `Checker/Expressions/LiteralExpressions.cs` owns the entry point.
- `Checker.ObjectLiteralFreshness.cs` ports `newAnonymousType`,
  `getRegularTypeOfObjectLiteral`, `transformTypeOfMembers`,
  `getObjectLiteralIndexInfo`, effective property-name resolution, and
  `getPropertyNameFromType`. The fresh object type is distinct from its cached
  regular clone; regular cloning recursively removes freshness from nested
  property types while preserving unchanged symbol identity. The complete
  implementation is exposed as `GetRegularTypeOfObjectLiteralCore`, and
  `Checker/Relations.GetRegularTypeOfObjectLiteral` now delegates directly to
  it while retaining the upstream fast path for non-fresh types.
- `Checker.ObjectLiteralSpreads.cs` ports `checkSpreadPropOverrides`,
  `getSpreadType`, `getIndexInfoWithReadonly`, `isValidSpreadType`,
  `tryMergeUnionOfObjectTypeAndEmptyObject`, `isSpreadableProperty`, and
  `getSpreadSymbol`. Spread folding preserves left/right symbol links, optional
  property merging, readonly conversion, spread override diagnostics TS2783
  with related TS2785, and index-info identity.

The shared union builder in `Checker/Types/UnionTypes.cs` stops before subtype
reduction. `GetSubtypeReducedUnionForObjectLiteral` applies the upstream
subtype-removal step for the supported primitive, anonymous-object, and tuple
relation domain; class-derivation and union-constrained type-parameter cases
throw `NotSupportedException`. It is used where the Go object-literal slice
requests `UnionReductionSubtype` (computed index values and optional spread
merges).

The two-mapping literal widening helper restores the upstream mutable-location
behavior for literal unions: each constituent is widened to its primitive type
and unique symbol widening is mapped separately. This stays inside the object
literal slice while reusing the mainline literal/cache helpers.

Shorthand property names, computed property-name identifiers, and nested
literals run through the merged `Checker/Expressions` checker via the real
`CheckExpressionEx` path. `CheckExpressionWorker` dispatches both object and
array literals, and const-context propagation reaches object literals inside
arrays, spreads, parentheses, and property assignments. The direct forms are
compared with the pinned Go checker, including flow narrowing of referenced
variables.

Unported branches fail explicitly:

- object-literal methods and get/set accessors require function/deferred-node
  checking;
- inference-mode intra-expression inference sites require an inference context;
- union contextual types require discriminant selection;
- dynamic computed-property contextual lookup requires computed-index checking;
- non-const type assertions require the assertion checker slice;
- destructuring assignment (`checkObjectLiteralAssignment`), rich TS2353/TS2561
  excess-property diagnostics, and deprecated-property contextual checks remain
  in their owning relation, assignment, and diagnostics slices.

`Relations/Checker.Relations.cs` now delegates fresh object-literal
regularization to `GetRegularTypeOfObjectLiteralCore`. Relation checks against a
single anonymous target, fresh-property excess detection, regular-clone
assignability, and call-applicability callers share the same cached regular
clone. The existing `checkrelations` differential suite remains green after the
wiring.

`eng/verify/checkliteralobj` differentially compares this slice against the
pinned Go checker through the normal expression worker using real parsed and
bound source. It also asserts the core C# invariants directly so a shared setup
mistake cannot pass silently.
