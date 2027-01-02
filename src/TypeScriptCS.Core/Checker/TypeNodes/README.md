# Checker/TypeNodes

Apache-2.0 modifications: this package ports type-node dispatch, alias metadata,
type-literal/function/constructor node allocation, and tuple/array node dispatch
from the pinned TypeScript v7.1.2 Go checker.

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
