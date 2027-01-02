# Checker/PropertyAccess

Apache-2.0 modifications: this directory ports the property-access and basic
element-access paths from `.reference/TypeScript/tsc/internal/checker/checker.go`
`utilities.go`, and `core/core.go`. It reuses the shared Checker object-type
member queries, name resolution, symbol-to-type links, relations, flow graph,
type display, and diagnostic collection rather than introducing alternate type
or symbol models.

The slice provides these entry points, dispatched from `CheckExpressionWorker` in
`Checker/Expressions/LiteralExpressions.cs`:

- `CheckPropertyAccessExpression`, `CheckPropertyAccessChain`, and
  `CheckPropertyAccessExpressionOrQualifiedName`
- `CheckNonNullExpression`, `CheckNonNullAccessType`, `GetOptionalExpressionType`, and
  `PropagateOptionalTypeMarker`
- `CheckIndexedAccess`, `CheckElementAccessChain`, and
  `CheckElementAccessExpression`
- `GetIndexedAccessType`, `GetIndexedAccessTypeEx`, and
  `GetIndexedAccessTypeOrUndefined`, the single shared Go-faithful implementation
  reused by `Checker/ArrayLiterals` and `Checker/IndexedAccess`

The supported property path resolves existing and missing named interface and
resolved object members, optional properties, readonly writes, index-signature
fallback, `noUncheckedIndexedAccess`, `noPropertyAccessFromIndexSignature`,
deferred TS2339 reporting with deduplication and Go-order spelling suggestions,
strict-null and optional-chain type propagation, private-modifier class member
reference tracking (including the recursive method/getter suppression rule),
and TS2341 accessibility diagnostics within and outside the declaring class.
The basic element path
resolves literal string and number keys (reusing `Checker/ObjectLiterals`'
`GetPropertyNameFromType`), named members, string/number index
signatures, readonly index writes, boolean/invalid keys, missing-property
TS2339/TS7053 chains, optional-chain propagation, deferred generic cache
identity, tuple/array indexed access, and `keyof`-aligned access flags.

`Checker.AccessNullability.cs` delegates nullability facts to the shared
type-fact evaluator, so intersection and instantiable types resolve through
their shared base constraints and structured-fact paths. Non-null results reuse
shared filtering, mapping, union reconstruction, global `NonNullable`
instantiation, and the upstream intersection fallback.
`Checker.AccessTypeDisplay.cs` preserves
named interface display in diagnostic arguments while the shared TypeDisplay
slice still rejects structural class/interface serialization. Both adapters
delegate to the shared type system and retain Go order and identity rules.

Identifier expression checking is reused from `Checker/Expressions`
(`CheckIdentifier`), and property flow container resolution reuses the shared
`GetControlFlowContainer` implementation in that same slice. The full entry
points `CheckPropertyAccessExpression` and `CheckIndexedAccess` therefore run
over parsed identifiers through the shared expression path. `CheckExpression`
dispatches `PropertyAccessExpression` to `CheckPropertyAccessExpression` with
`writeOnly: false` and `ElementAccessExpression` to `CheckIndexedAccess`, so
top-level and nested accesses use the same Go worker path. Callers that
already computed a receiver type may still use
`CheckPropertyAccessExpressionOrQualifiedName`, `CheckElementAccessExpression`,
`CheckNonNullAccessType`, and the type-level optional-chain helpers directly.

Private identifiers (`#`), protected/super/abstract accessibility, deprecated-
member suggestions, alias-accessibility tracking, Promise unwrapping
diagnostics, DOM empty-element suggestions, mapped-type indexed-access
operations, generic reference constraint substitution, base-class property
flow, and TypeLiteral annotations in the shared TypeNodes slice fail explicitly
with `NotSupportedException` instead of returning fabricated results.
