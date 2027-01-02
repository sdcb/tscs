# Checker indexed access and keyof

Source: microsoft/TypeScript v7.1.2, commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`.reference/TypeScript/tsc/internal/checker/checker.go`, `types.go`, and
`utilities.go`. Apache-2.0 modifications for the TypeScriptCS port.

This slice owns the type-level `keyof` operations, deferred indexed-access
models and constraints, and AST type-node entry points while reusing the
production `Ast`, `ObjectTypes`, `Symbols`, `Types`, `TypeNodes`, `Relations`,
`TypeDisplay`, and `Diagnostics` contracts. The shared indexed-access lookup
and diagnostics are implemented once in `Checker/PropertyAccess`.

`GetIndexType` and `GetIndexTypeEx` are the single production key-index
implementation for both general and mapped types. They collect property names
from layout properties and index-signature keys into literal unions, and
delegate mapped keys to the mapped-types constraint, name-type, and mapper
helpers. Interface and class references therefore use uninstantiated layout
symbols, preserving the upstream deferral of member instantiation. Union keys
intersect, intersection keys union, generic keys use the shared `CachedTypes`
index-type slots, and `PropertiesTypesKey` caches completed key sets by type
ID, include flags, and origin inclusion.

Deferred indexed-access types share the upstream `getIndexedAccessKey` cache
layout and preserve persistent access flags and alias identity. Generic
constraints are computed through `GetConstraintOfIndexedAccess` and cached in
the existing `IndexedAccessType` slot. Validation of deferred keys against
`keyof T`, numeric index applicability, and private/protected constituent
members is provided by the single shared implementation in
`Checker/PropertyAccess`.

`GetTypeFromIndexedAccessTypeNode` and `GetTypeFromKeyOfTypeOperatorNode`
implement the two upstream AST-node branches and share `TypeNodeLinks` with the
existing `Checker/TypeNodes` slice. The top-level `GetTypeFromTypeNode` and
`GetTypeFromTypeOperatorNode` switches remain owned by `Checker/TypeNodes`; the
dispatch integration is a direct delegation to these entry points.

Mapped-type `keyof` and generic mapped-name deferral are integrated here, while
mapped-object indexed-access constraints, computed-name late binding,
contextual indexed access, and deprecated suggestion emission remain explicit
`NotSupportedException` boundaries. Expression element access, reference
marking, readonly checks, and flow-sensitive indexed access are handled by the
shared property-access path. Type-level missing-property,
missing-index-signature, and invalid index-key diagnostics use the shared
diagnostic collection.

`InitializeIndexedAccessTypes` creates the shared string-or-number union,
string-or-number-or-symbol union, and the absent-constraint sentinel. The
accessors also initialize these values lazily so standalone callers that only
run `InitializePrimitiveTypes` retain upstream behavior once an indexed-access
operation is requested.
