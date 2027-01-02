# Checker/Relations

Apache-2.0 modifications: this directory ports checker relation traversal,
structured object comparison, variance measurement, relation caches, signature
comparison, and relation error elaboration from Microsoft TypeScript v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The upstream Go sources are
`.reference/TypeScript/tsc/internal/checker/relater.go` and
`.reference/TypeScript/tsc/internal/checker/checker.go`.

The class, interface, and generic-object comparison slice adds:

- structural class and interface assignment, subtyping, strict subtyping,
  identity, and comparability through shared object-member resolution,
- private-property nominal checks, readonly strict-subtype ordering, optional
  member rules, index signatures, and recursive property comparison,
- generic-reference variance measurement with marker types, explicit `in`/`out`,
  independent parameters, circular variance-stack handling, and reliability
  propagation,
- deferred type-reference argument resolution and single-base normalization for
  non-augmenting class or interface references,
- constrained type-parameter relation paths and normalized generic relation
  cache keys, including constrained and unconstrained parameters,
- cycle-safe relation preflight by exact checker type identity, without a depth
  threshold, while recursive comparisons still use the upstream relation cache
  and active-stack maybe-key mechanism.

Object-bearing intersections, discriminated-union object fallback, mapped and
reverse-mapped object relations, protected override checks, variadic tuple rest
construction, and conditional, indexed-access, template-literal, and
substitution relation branches remain explicit `NotSupportedException`
boundaries. Call and construct signature comparison remains in
`Checker.SignatureComparisons.cs` and `Relater.Signatures.cs`; diagnostic
elaboration remains in `RelationElaboration.cs` and the diagnostics slice.

The arrow-function elaboration slice adds:

- expression-bodied arrow return elaboration for unannotated parameters, with
  block bodies and annotated parameters declining exactly as in upstream
  `elaborateArrowFunction`,
- source return resolution through the function-expression signature bridge,
  unioning the return types of all target call signatures in signature order,
- recursive elaboration of the arrow's return expression before falling back to
  a return-position relation diagnostic, including parenthesized expressions,
  nested arrows, literals/unions, and object-literal element elaboration,
- TS6502 related information from the target signature declaration and the
  upstream `createPromiseType`, `unwrapAwaitedType`, and checked global
  `Promise`/`Awaited` lookup used by the TS1356 missing-async suggestion.

The `checkdiag` oracle mirrors the no-Promise resolver state for standalone
checks, so the TS1356 suggestion with an available global `Promise` is compiled
and implemented but not differentially exercised there. Arrows that decline
elaboration fall through to the existing outer signature diagnostics slice;
full callable-signature compatibility pyramids and thenable Promise unwrapping
inside `getAwaitedTypeNoAlias` remain follow-up slices.

`eng/verify/checkstructrel` differentially evaluates 755 observations against
the read-only Go checker, and `eng/oracle/check-smoke` exercises the integration
through `SourceChecker`.
