# Checker Flow

This slice ports the verifiable portions of `getFlowTypeOfReference` from the pinned
Go compiler source under `.reference/TypeScript/tsc/internal/checker/flow.go` and
`utilities.go`. The implementation consumes the real `Ast.FlowNode` graph produced by
`TypeScriptCS.Binder` and delegates predicate narrowing to `Checker/Narrowing`.

Implemented paths:

- `GetFlowTypeOfReference` / `GetFlowTypeOfReferenceEx`, including flow-node lookup,
  pooled `FlowState`, depth protection, shared-flow result caching, and the upstream
  unreachable/non-null parent fallback.
- `GetTypeAtFlowNode` for assignment, condition, branch label, start, reduce label,
  loop label, array mutation, call effects, single-antecedent labels, and the
  unreachable/default path. Nested `Start` nodes follow the enclosing function
  container, which allows closed-over references to continue through outer flow.
- Loop-label fixed-point analysis through `GetTypeAtFlowLoopLabel`, including the
  first non-looping antecedent fast path, recursive back-edge analysis with an
  in-process stack, incomplete-union cutoffs, serialized flow-reference cache keys,
  and checker-wide `FlowLoopKey` result caching with nested-loop restart semantics.
- Flow reference cache keys through `GetFlowReferenceKey` / `WriteFlowCacheKey` for
  identifiers, `this`, qualified names, property/element accesses, binding patterns,
  and function forms, plus the supporting constant-variable, entity-name, property-name,
  and conservative assignment-marking helpers used by cache safety checks.
- Simple assignment and variable-declaration narrowing through
  `GetInitialType` / `GetAssignedType`, `GetAssignmentReducedType`, compound-like
  assignment base types, and the `NoImplicitAny` `AutoType` / `AutoArrayType` branches,
  including union literal widening, empty-array evolving types, primitive `any[]`
  fallback, and manifest array finalization.
- Condition narrowing through the existing `NarrowType` implementation for `typeof`,
  `null` equality, truthiness/falsiness, logical expressions, and parenthesized or
  non-null conditions, including up to five levels of aliased conditional identifier
  inlining for unannotated constant-variable initializers and constant references.
- Constraint substitution for narrowing generic or `NoInfer` references through
  `GetNarrowableTypeForReferenceForFlow`, including `NoInfer` base-type unwrapping,
  union/nullable-constraint detection through intersections, constraint-position and
  contextual-type checks, generic-index element-access preservation, and
  `CheckMode.Inferential` suppression.
- Branch-label merging with reference-identity de-duplication, declared-type
  fast paths, evolving-array element unions, primitive union construction (including
  primitive-only subtype reduction through equivalent literal reduction), and
  declared-union identity restoration.
- Array-mutation flow for `push`, `unshift`, and numeric element assignments,
  including context-free element typing and evolving-array accumulation.
- Call effects for assertion calls without typed predicates, never-returning
  signatures, and normal call classification through expression-statement dotted
  names. Reachability honors false assertion arguments and never-return calls.
- Upstream assignment-position marking (`EnsureAssignmentsMarked`,
  `MarkNodeAssignmentsWorker`, and `ExtendAssignmentPosition`) used to decide
  whether a closed-over parameter or mutable local is past its last assignment.
- Reachability for the supported assignment/condition/branch/start/call graph shapes,
  and reference matching over resolved checker symbols. Reference matching populates
  missing `SymbolNodeLinks` for identifier operands in source-check order before
  matching; callers must populate `SymbolNodeLinks` for identifiers that match a
  distinct reference or declaration.

Explicitly blocked until their owning checker slices are present:

- Switch-clause and switch-exhaustiveness flow.
- Typed assertion-predicate narrowing, `instanceof` call effects, optional-chain
  call effects, and `this`/`super` dotted-name effect classification.
- Structured subtype-reduced or foreign-type branch unions; primitive-only subtype
  reduction is supported, and structured `AutoArrayType` assignment relations stop
  explicitly at the relation boundary.
- Binding-element/destructuring, for-of iteration, structured/discriminant property
  flow, and declaration diagnostics.
- Conditions that require the expression slice to resolve non-literal identifiers
  such as `x !== undefined`; `typeof x === "undefined"` is supported instead.

Use `eng/verify/checkflow` for the differential Go oracle verification of this slice.
`eng/verify/checkidentifier` exercises the cross-function/module identifier path,
including the Vue `makeMap.ts` corpus source, loops, array mutation, and calls.
