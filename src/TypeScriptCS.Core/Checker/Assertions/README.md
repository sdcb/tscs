# Checker/Assertions

Apache-2.0 modifications: this package ports the assertion-expression slice from
`microsoft/TypeScript` v7.1.2 commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`.reference/TypeScript/tsc/internal/checker/checker.go` (`checkAssertion`,
`checkAssertionDeferred`, `checkSatisfiesExpression`, and the assertion branch
of `checkDeferredNode`). Assertion syntax reuses the shared
`Checker/ModuleDeclarations` `ShouldCheckErasableSyntax` method.

`CheckAssertion` preserves the upstream ordering: `<T>x` syntax diagnostics run
first, the operand is checked with the caller's `CheckMode`, the assertion type
node is resolved, const assertions retain their argument validation and regular
literal result, and non-const assertions record the operand type before queuing
the deferred overlap check and returning the target type. `CheckSatisfiesExpression`
resolves the target before checking the operand, checks assignability with the
shared elaboration path, and returns the operand type.

The checker uses the shared AST nodes, `AssertionLinks`, type-node resolution,
literal/object regularization, widening, comparability and assignability relations,
and diagnostic collection. Positive-width integer offsets remain UTF-8 byte
offsets from the shared AST; the erasable-syntax diagnostic uses the same
`SkipTrivia(node.Pos())..expression.Pos()` range as Go.

Deferred assertion checks keep the upstream current-node save/restore and
instantiation-count reset. They execute through the checker's shared deferred
diagnostic callback queue because the source-file deferred-node kind switch is
owned by `Checker/SourceChecking` outside this slice. Repeated expression checks
deduplicate queued assertion nodes, matching the upstream ordered set.

Known slice boundaries are inherited from shared dependencies: generic
type-argument cases outside the shared declaration helper, structured relation
diagnostics outside the shared relation reporter, and enum/object type display
fail explicitly rather than fabricating types or diagnostics.

`eng/verify/checkassertions` compares real-program C# assertions and satisfies
expressions against the pinned Go checker, including exact diagnostic ranges,
messages, chains, and result type identity/shape.
