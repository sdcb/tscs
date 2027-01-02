# Checker/TypeNodes

Apache-2.0 modifications: this package ports type-node dispatch, alias metadata,
type-literal/function/constructor node allocation, and tuple/array node dispatch
from the pinned TypeScript v7.1.2 Go checker. `ConditionalType` and `InferType`
nodes route into the shared `Checker/ConditionalTypes` implementation, while a
`UniqueKeyword` operator follows the upstream declaration-eligibility check and
uses a checker-local cache keyed by canonical declaring symbol identity.
`IndexedAccessType` nodes and the `KeyOfKeyword` operator delegate to the
shared `Checker/IndexedAccess` entry points, preserving their node-link cache
and type identity.

`MappedType` nodes delegate to `Checker/MappedTypes`. The conditional-flow
wrapper applies the mapped-type template constraint for array- and tuple-
constrained homomorphic parameters, matching the upstream substitution without
keeping a second node resolver in the mapped-types slice.

`GetTypeFromTypeNode` owns node-kind dispatch and conditional-flow wrapping.
Named `TypeReference`, `ExpressionWithTypeArguments`, and `TypeQuery` nodes call
the single shared implementations in `Checker/Symbols`, so locally bound type
parameters, aliases, interfaces, and simple `typeof` queries all use the same
symbol, diagnostic, and cache path. This package does not keep a second lexical
resolver.

Tuple targets, normalization, synthesized symbols, and caches reuse
`Checker/Types/TupleTypes`; array node dispatch still requires real initialized
global array targets. `GetTypeFromTypeLiteralOrFunctionOrConstructorTypeNode`
creates cached anonymous object types from bound AST symbols and delegates
members, call/construct signatures, and index signatures to `Checker/ObjectTypes`
and `Checker/Signatures`. Deferred bound-alias `TypeReference` creation remains
explicitly unsupported. The shared `ResolveTypeReferenceName` seam delegates to
the integrated `Checker/NameResolution` resolver and canonical
Program/Diagnostics state.

Unique symbol types preserve upstream allocation order and naming: an eligible
const variable, readonly property signature, or static readonly property gets
one cached `UniqueESSymbol` type named with the internal symbol prefix, declaring
symbol name, and 64-bit symbol ID; other uses return the shared `symbol` type
or `error` type exactly where the Go checker does. Template literal types and
inference-context conditional evaluation remain explicit boundaries owned by
their respective slices.
