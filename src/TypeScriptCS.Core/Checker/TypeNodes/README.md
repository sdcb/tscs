# Checker/TypeNodes

Apache-2.0 modifications: this package ports the type-node dispatch and tuple
and array node construction from the pinned TypeScript v7.1.2 Go checker.

`GetTypeFromTypeNode` owns node-kind dispatch and conditional-flow wrapping.
Named `TypeReference`, `ExpressionWithTypeArguments`, and `TypeQuery` nodes call
the single shared implementations in `Checker/Symbols`, so locally bound type
parameters, aliases, interfaces, and simple `typeof` queries all use the same
symbol, diagnostic, and cache path. This package does not keep a second lexical
resolver.

Tuple and array construction remains here because it owns target synthesis,
element metadata, normalization, and reference caching. Deferred bound-alias
metadata still fails explicitly until the type-alias metadata slice supports
it. The shared `ResolveTypeReferenceName` seam delegates to the integrated
`Checker/NameResolution` resolver and canonical Program/Diagnostics state.
