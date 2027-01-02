# Checker/TypeArguments

Apache-2.0 modifications: this package ports the default and omitted generic
type-argument slice from the pinned TypeScript v7.1.2 Go checker. It preserves
`fillMissingTypeArguments` ordering: explicit arguments are copied first,
omitted slots are seeded with the error type to block invalid forward
references, defaults are instantiated with the progressively filled argument
list, and remaining slots receive `unknown` in TypeScript or `any` in
JavaScript implicit-any contexts.

The slice resolves declaration-backed defaults and constraints without changing
the shared `Checker/Types` models. Default recursion, circular defaults,
instantiated type parameters, and declaration defaults that reference earlier
parameters follow the upstream cache and mapper behavior. Resolution markers
live in this slice's checker state, while resolved defaults are primed into the
shared type-parameter cache so existing inference callers can reuse them safely.
Constraint resolution reuses the existing constraint and base-constraint
routines, including the upstream `any` to `unknown` mapping, mapped-key
constraint behavior, recursive dependency priming, and circular-constraint
diagnostics.

Type-reference helpers return effective arguments by node or index, locate
alias and reference-target parameters, and expose default-or-unknown lookup.
`Checker/Symbols` connects these helpers to defaulted generic aliases and
interfaces, while class declared-type construction and the shared type models
remain outside this slice.
