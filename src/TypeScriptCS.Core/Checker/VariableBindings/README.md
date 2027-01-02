# Checker / VariableBindings

Apache-2.0 modifications: this slice ports variable destructuring and binding-element
type analysis from `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), using only the Go implementation at
`.reference/TypeScript/tsc/internal/checker/checker.go`.

`Checker.VariableBinding` is the independent integration entry. It accepts a real
`VariableDeclaration` whose name is a binding pattern or a `BindingElement`, runs the
supported grammar and type-analysis path, and returns the checked type. The same
partial `Checker` also exposes the upstream-named helpers `CheckBindingElement`,
`GetTypeForBindingElement`, `GetTypeForBindingElementParent`,
`GetBindingElementTypeFromParentType`, `AssignBindingElementTypes`,
`GetTypeFromBindingPattern`, `GetTypeFromObjectBindingPattern`,
`GetTypeFromArrayBindingPattern`, and `GetTypeFromBindingElement`.

`Checker/Declarations` now routes real binding-pattern `VariableDeclaration` nodes
through `CheckVariableLikeDeclarationForBindings` after its upstream grammar check.
This is the same ordered path used by `CheckVariableBinding`: decorators, type-node
checking, recursive binding-element checks, whole-pattern initializer checking, and
assignment failures delivered through `TypeAssignabilityFailureSink`.

The port reuses `Checker/TypeNodes` for explicit tuple and array annotations,
`Checker/ObjectTypes` for property and index lookup, `Checker/Types` for tuple and
union identities and caches, and `Checker/Declarations` for declaration initializer
widening. Tuple base types are initialized lazily as `Array<T0 | T1 | ...>` before
index or member lookup, preserving upstream allocation order for destructuring.

Supported paths cover array and tuple patterns (holes, defaults, nested patterns,
rest elements, out-of-bounds access, and empty/rest-only patterns), object patterns
(shorthand and renamed properties, literal and numeric keys, defaults, computed
literal and identifier keys, nested patterns, simple property type-literal
annotations, and non-generic object rest), and contextual binding
types for defaulted destructuring parameters at the helper level.
Object destructuring resolves flow types through synthetic `parent["property"]`
element-access nodes at the upstream position, and binding-local type-fact
evaluation covers the object and union branches needed by strict-null destructuring
without duplicating the shared primitive-facts implementation. Array-like parents
without a numeric index signature fall back to `any`, matching the outer upstream
`checkIteratedTypeOrElementType` contract.

The slice intentionally fails with `NotSupportedException` for unported behavior:
parameter binding patterns, generic, mapped, or
multi-constituent union object rest types, iterable protocols outside arrays/tuples,
private or non-public property accessibility, non-public rest diagnostics, union
computed keys, implicit-any reporting, non-object rest diagnostics, and unported
diagnostics or expression forms. These boundaries avoid placeholder results and
can be replaced as the owning checker slices land.
