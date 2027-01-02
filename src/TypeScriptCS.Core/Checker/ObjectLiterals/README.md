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
  `checkObjectLiteralMethod`, `checkExpressionForMutableLocation`,
  `hasDefaultValue`, `getApparentTypeOfContextualType`,
  `discriminateContextualTypeByObjectMembers`,
  `getMatchingUnionConstituentForObjectLiteral`, `isPossiblyDiscriminantValue`,
  `getContextualTypeForObjectLiteralElement`, `getContextualTypeForObjectLiteralMethod`,
  and `checkGrammarObjectLiteralExpression`.
  Object flags, readonly `as const` properties, computed names, optional
  defaults, property declaration copying, symbol target links, and insertion
  order follow the Go implementation. Scalar initializers run through the real
  `CheckExpressionEx` pipeline, which also dispatches nested object literals,
  arrays, omitted expressions, and const assertions. Object literals therefore
  have no local recursive dispatch path; `CheckExpressionWorker` in
  `Checker/Expressions/LiteralExpressions.cs` owns the entry point.
- Union object-literal contextual types are discriminated in upstream order:
  explicit literal/shorthand discriminant properties first, then omitted optional
  discriminant properties (`undefined`), with the discriminator cache keyed by
  node ID and contextual type ID. Selection follows Go's `Ternary` refinement so
  erroneous discriminants do not eliminate every constituent. Unions of at least
  ten object constituents also build the upstream key-property candidate and
  constituent map. Contextual element lookup uses `getTypeOfPropertyOfContextualType`
  and maps index-signature lookup across union constituents, including dynamic
  computed property expressions.
- `Checker.ObjectLiteralMembers.cs` ports object-literal method and accessor
  checking: `checkFunctionExpressionOrObjectLiteralMethod`,
  `contextuallyCheckFunctionExpressionOrObjectLiteralMethod`,
  `checkFunctionExpressionOrObjectLiteralMethodDeferred`,
  `checkAccessorDeclaration`, `getTypeOfAccessors`,
  `getAnnotatedAccessorType`, and object-member return inference. It reuses the
  real `FunctionExpressions` contextual-signature and parameter-assignment
  helpers, `Signatures` declaration construction, `Grammar` member validation,
  `Flow` return-path checks, and `Diagnostics`. Methods receive contextual
  parameter types, explicit or inferred returns, computed property names, and
  call signatures. Getter and setter declarations merge through the bound
  accessor symbol, preserving explicit getter, setter, and inferred getter read
  type precedence. Bodies are scheduled through the shared deferred diagnostic
  callback queue because `Checker/SourceChecking` owns the deferred-node switch;
  block and `if` traversal support return checking, while returns nested in other
  control-flow statements fail explicitly.
- Object-literal variable and member-return widening uses the shared
  `Checker/Symbols/Checker.Symbols.Widening.cs` implementation of
  `getWidenedType`, `getWidenedTypeWithContext`, `getWidenedTypeOfObjectLiteral`,
  `getWidenedProperty`, `getPropertiesOfContext`, `getSiblingsOfContext`,
  `getUndefinedProperty`, and `WideningContext`. There is no duplicate widening
  implementation in this directory; its property queries call
  `GetTypeOfSymbolForObjectLiteral` so accessor properties retain their real
  getter/setter semantics.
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
  with related TS2785, and index-info identity. Freshness, spread, index-info,
  widening, and verifier queries use `GetTypeOfSymbolForObjectLiteral` so
  accessor properties resolved in this slice retain the real accessor symbol.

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

Unported or cross-slice branches fail explicitly:

- general property reads of object-literal accessors still delegate through
  `Checker/Symbols.GetTypeOfSymbol`; its current `getTypeOfAccessors` stub is
  outside this slice, while accessor checking, body diagnostics, freshness,
  spread, widening, and the dedicated verifier resolve through
  `GetTypeOfSymbolForObjectLiteral`;
- return statements nested in loops, switches, labeled statements, or `try`
  blocks inside object-literal members require the owning `SourceChecking`
  deferred-node dispatch;
- inferential or `SkipGenericFunctions` single-generic-call-signature
  instantiation and inferential contextual parameter inference for object
  methods fail explicitly;
- return-expression narrowing of a generic method's type-parameter value
  requires the `Checker/Flow` constraint-substitution slice and fails
  explicitly;
- binding-pattern member parameters, accessor decorators, and late-bindable
  computed accessor names fail explicitly;
- destructuring assignment (`checkObjectLiteralAssignment`), rich TS2353/TS2561
  excess-property diagnostics, and deprecated-property contextual checks remain
  in their owning relation, assignment, and diagnostics slices.
- relation checks of a fresh object literal against a union target still reach
  `Relations.FindExcessPropertyForRelation`'s explicit union-target boundary;
  discriminated contextual lookup itself does not depend on that relation branch.

`Relations/Checker.Relations.cs` now delegates fresh object-literal
regularization to `GetRegularTypeOfObjectLiteralCore`. Relation checks against a
single anonymous target, fresh-property excess detection, regular-clone
assignability, and call-applicability callers share the same cached regular
clone. The existing `checkrelations` differential suite remains green after the
wiring.

`eng/verify/checkliteralobj` differentially compares this slice against the
pinned Go checker through the normal expression worker using real parsed and
bound source. It covers methods and accessors in strict and loose null modes,
explicit and omitted optional discriminants, dynamic computed contextual lookup,
asserts signature, flag, type, and diagnostic invariants directly, and runs real
`SourceChecker` Program scenes for `check-smoke`-style object-method calls,
accessor declarations, and valid/invalid omitted-optional-discriminant contexts.
