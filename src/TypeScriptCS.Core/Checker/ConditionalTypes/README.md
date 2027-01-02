# Checker conditional types

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The sole upstream source is
`.reference/TypeScript/tsc/internal/checker/checker.go` together with the
existing `ConditionalRoot` and `ConditionalType` models from
`.reference/TypeScript/tsc/internal/checker/types.go`.

The partial `Checker` slice in this directory ports conditional-type node
resolution, eager and deferred construction, root instantiation caching,
distributive instantiation over unions and `never`, constraint instantiation,
permissive/restrictive true/false selection, lazy branch materialization,
immediately nested false-branch folding, generic tail-recursion lookup, outer
and inferred type-parameter collection, distributive-context detection,
distributed type-parameter identity, and non-distributed conditional identity.
It reuses the mainline type hierarchy, `TypeMapper`, union and relation
pipelines, type-parameter state, AST links, and literal/tuple helpers.

The implementation keeps the upstream order of instantiation and cache writes.
In particular, a non-distributive generic conditional seeds its root cache with
the declared type, while a distributive conditional leaves the identity entry
absent so that instantiating it with its parameter spells a distinct deferred
type. True, false, and inferred-true branches are stored only on the
`ConditionalType` instance that first requests them.

## Integration gaps outside this slice

- `Checker.TypeNodes` does not dispatch `Kind.ConditionalType` or
  `Kind.InferType` yet. Callers in this directory use
  `GetTypeFromConditionalTypeNode` directly; the future TypeNodes change should
  route those two kinds to `GetTypeFromConditionalTypeNode` and
  `GetTypeFromInferTypeNode`.
- Evaluating a conditional with `infer` requires the inference context,
  constraint inference, and inference mapper owned by the inference slice. This
  slice exposes `GetInferTypeParameters`, `GetTypeFromInferTypeNode`, and the
  lazy inferred-branch accessor, and fails with `NotSupportedException` when
  evaluation reaches the missing inference context.
- `InstantiateTypeWorker` still has a placeholder throw for conditional types.
  Direct calls to `GetConditionalTypeInstantiation` and child instantiation in
  this slice route through the implemented conditional path; general
  instantiation of unions or object types containing conditional constituents
  needs the TypeNodes/instantiation integration change.
- Conditional flow constraints under mapped types explicitly fail in the
  existing TypeNodes slice. Context-sensitive arrow/function-expression outer
  type parameters require the signature slice and also fail explicitly.
- The 1000-step aliased tail-recursion guard is translated, but recursive type
  alias references cannot currently reach conditional resolution because the
  TypeNodes type-reference path still lacks conditional dispatch.
- The existing relation slice lacks the complete Go type-parameter constraint
  shortcut. Conditional evaluation that only needs union/primitive relation
  results is complete here; forced restrictive relation between free type
  parameters remains dependent on that slice.
