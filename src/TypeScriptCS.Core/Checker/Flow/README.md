# Checker Flow

This slice ports the first verifiable part of `getFlowTypeOfReference` from the pinned
Go compiler source under `.reference/TypeScript/tsc/internal/checker/flow.go` and
`utilities.go`. The implementation consumes the real `Ast.FlowNode` graph produced by
`TypeScriptCS.Binder` and delegates predicate narrowing to `Checker/Narrowing`.

Implemented paths:

- `GetFlowTypeOfReference` / `GetFlowTypeOfReferenceEx`, including flow-node lookup,
  pooled `FlowState`, depth protection, shared-flow result caching, and the upstream
  unreachable/non-null parent fallback.
- `GetTypeAtFlowNode` for assignment, condition, branch label, start, reduce label,
  single-antecedent labels, and the unreachable/default path.
- Simple assignment and variable-declaration narrowing through
  `GetInitialType` / `GetAssignedType`, `GetAssignmentReducedType`, compound-like
  assignment base types, and the `AutoType`-specific branch where its dependencies are
  available.
- Condition narrowing through the existing `NarrowType` implementation for `typeof`,
  `null` equality, truthiness/falsiness, logical expressions, and parenthesized or
  non-null conditions.
- Branch-label merging with reference-identity de-duplication, declared-type
  fast paths, primitive union construction, and declared-union identity restoration.
- Reachability for the supported assignment/condition/branch/start graph shapes, and
  declaration-symbol matching for Binder assignment nodes. Callers must populate
  `SymbolNodeLinks` for identifiers that match a distinct reference/declaration.

Explicitly blocked until their owning checker slices are present:

- Call flow effects and assertion/never-return signatures.
- Switch-clause and switch-exhaustiveness flow.
- Loop-label fixed-point analysis and flow-loop caches.
- Array mutation and evolving-array flow.
- Subtype-reduced or foreign-type branch unions.
- Binding-element/destructuring, for-of iteration, generic/`NoInfer` constraint
  substitution, structured/discriminant property flow, and declaration diagnostics.
- Conditions that require the expression slice to resolve non-literal identifiers
  such as `x !== undefined`; `typeof x === "undefined"` is supported instead.

Use `eng/verify/checkflow` for the differential Go oracle verification of this slice.
