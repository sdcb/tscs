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
  assignment base types, and the `NoImplicitAny` `AutoType` / `AutoArrayType` branches,
  including union literal widening, empty-array evolving types, primitive `any[]`
  fallback, and manifest array finalization.
- Condition narrowing through the existing `NarrowType` implementation for `typeof`,
  `null` equality, truthiness/falsiness, logical expressions, and parenthesized or
  non-null conditions.
- Branch-label merging with reference-identity de-duplication, declared-type
  fast paths, evolving-array element unions, primitive union construction (including
  primitive-only subtype reduction through equivalent literal reduction), and
  declared-union identity restoration.
- Reachability for the supported assignment/condition/branch/start graph shapes, and
  declaration-symbol matching for Binder assignment nodes. Callers must populate
  `SymbolNodeLinks` for identifiers that match a distinct reference/declaration.

Explicitly blocked until their owning checker slices are present:

- Call flow effects and assertion/never-return signatures.
- Switch-clause and switch-exhaustiveness flow.
- Loop-label fixed-point analysis and flow-loop caches.
- Array-mutation flow nodes (`push`, `unshift`, and element assignments), although the
  evolving-array representation, empty-array assignment, operation-target detection,
  and finalization are present.
- Structured subtype-reduced or foreign-type branch unions; primitive-only subtype
  reduction is supported, and structured `AutoArrayType` assignment relations stop
  explicitly at the relation boundary.
- Binding-element/destructuring, for-of iteration, generic/`NoInfer` constraint
  substitution, structured/discriminant property flow, and declaration diagnostics.
- Conditions that require the expression slice to resolve non-literal identifiers
  such as `x !== undefined`; `typeof x === "undefined"` is supported instead.

Use `eng/verify/checkflow` for the differential Go oracle verification of this slice.
