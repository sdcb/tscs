# Checker/Symbols

Apache-2.0 modifications: this package ports the symbol-to-type entry path from
the pinned TypeScript v7.1.2 Go checker. It preserves the upstream
`GetTypeOfSymbol` dispatch order, check-flag precedence, value-symbol link
caching, type-resolution cycle tracking, and variable-like declaration ordering.

The supported path binds real parsed declarations and resolves explicit type
annotations through the existing `GetTypeFromTypeNode` implementation. Optional
parameters and properties reuse the existing optionality and union builders.
Catch-clause annotations and unannotated catch variables follow the upstream
`any`/`unknown` selection rules.

Inference without an annotation, accessors, aliases, mapped and instantiated
symbols, control-flow types, and diagnostics remain in their owning checker
slices. Encountering one of those paths throws `NotSupportedException` with the
missing upstream feature name.
