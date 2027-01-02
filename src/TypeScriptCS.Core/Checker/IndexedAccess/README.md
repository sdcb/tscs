# Checker indexed access and keyof

Source: microsoft/TypeScript v7.1.2, commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`.reference/TypeScript/tsc/internal/checker/checker.go`, `types.go`, and
`utilities.go`. Apache-2.0 modifications for the TypeScriptCS port.

This slice ports the type-level `keyof` and indexed-access operations while
reusing the production `Ast`, `ObjectTypes`, `Symbols`, `Types`, `TypeNodes`,
`Relations`, `TypeDisplay`, and `Diagnostics` contracts. It adds no parallel
type model or property resolver.

`GetIndexType` and `GetIndexTypeEx` collect property names from layout
properties and index-signature keys into literal unions. Interface and class
references therefore use uninstantiated layout symbols, preserving the
upstream deferral of member instantiation. Union keys intersect, intersection
keys union, generic keys use the shared `CachedTypes` index-type slots, and
`PropertiesTypesKey` caches completed key sets by type ID, include flags, and
origin inclusion.

`GetIndexedAccessType`, `GetIndexedAccessTypeEx`, and
`GetIndexedAccessTypeOrUndefined` resolve property access, string and number
index signatures, union key reads and writes, `includeUndefined`, unchecked
expression reads, tuple fixed indices, and generic deferral. Deferred types use
the upstream `getIndexedAccessKey` byte layout and preserve the persistent
access flags and alias identity. Generic constraints are computed through
`GetConstraintOfIndexedAccess` and cached in the existing `IndexedAccessType`
slot. `CheckIndexedAccessIndexType` validates deferred generic keys against
`keyof T`, numeric index applicability, and private/protected constituent
members while reusing the shared relation and diagnostic pipelines.

`GetTypeFromIndexedAccessTypeNode` and `GetTypeFromKeyOfTypeOperatorNode`
implement the two upstream AST-node branches and share `TypeNodeLinks` with the
existing `Checker/TypeNodes` slice. The top-level `GetTypeFromTypeNode` and
`GetTypeFromTypeOperatorNode` switches remain owned by `Checker/TypeNodes`; the
dispatch integration is a direct delegation to these entry points.

Mapped-type operations, computed-name late binding, expression element-access
side effects, flow-sensitive property access, contextual indexed access, and
deprecated suggestion emission remain explicit `NotSupportedException`
boundaries. Type-level missing-property, missing-index-signature, and invalid
index-key diagnostics use the shared diagnostic collection.

`InitializeIndexedAccessTypes` creates the shared string-or-number union,
string-or-number-or-symbol union, and the absent-constraint sentinel. The
accessors also initialize these values lazily so standalone callers that only
run `InitializePrimitiveTypes` retain upstream behavior once an indexed-access
operation is requested.
