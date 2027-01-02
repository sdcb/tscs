# Checker StatementChecking

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This slice ports the common control-flow statement checker from
`.reference/TypeScript/tsc/internal/checker/checker.go` and its statement grammar
helpers from `.reference/TypeScript/tsc/internal/checker/grammarchecks.go`.
It keeps a dedicated statement dispatch and traversal entry that
`Checker/SourceChecking` delegates to for statement kinds it owns. The wiring entry
`CheckStatementsAndGetDiagnostics(SourceFile)` installs the standard
assignability-failure bridge, walks statements in source order, produces deferred
diagnostics, and returns the shared checker diagnostic collection. `CheckStatement`
preserves current-node state, type-resolution rollback on failure, JSDoc checking,
and uncalled reachability handling for each traversed statement.

The supported statement family is blocks with local flow-disable restoration,
`if`/`else` with truthiness and known-truthy callable checks, expression statements,
`do`/`while`, `for`, `for...in`, `for...of`, labeled `break`/`continue`, `with`,
`switch` including duplicate default clauses and fallthrough reachability, labeled
statements, `throw`, `try`/`catch`/`finally`, return statements through the shared
function-expression adapter, and the already landed declaration and expression
source-element families. Loop initializers reuse `Checker/Declarations`; for-in
loop variables recover the upstream string key type; for-of loop variables recover
array, tuple, or string element types through the shared iteration helper. Grammar
diagnostics use the existing converted `Checker/Grammar` reporters and shared
`DiagnosticsCollection`, preserving UTF-8 byte spans, diagnostic codes, arguments,
and ordering.

For `noFallthroughCasesInSwitch`, the checker calls the shared
`Checker/Flow.IsReachableFlowNode` at the upstream clause position and preserves
its reachability result or explicit unsupported failure without treating a clause
as unreachable.

The following dependencies remain outside this slice and throw
`NotSupportedException` when reached instead of returning an approximation:

- iterable protocol resolution for non-array/non-string objects and async iteration;
- structured object facts needed by known-truthy condition and loop-variable widening
  paths, and global `Extract` alias instantiation for generic for-in keys;
- flow paths not implemented by `Checker/Flow`, including switch-clause and
  exhaustiveness analysis, structured branch unions, typed assertion-predicate
  narrowing, and unsupported structured/discriminant property flow;
- binding-pattern declarations in for-in, for-of, catch clauses, and binding-element
  checking beyond the existing variable-binding slice;
- for-of destructuring assignment expressions;
- source-element kinds not dispatched by `Checker/SourceChecking`, including
  import-equals and namespace-export declarations, and unmigrated loop-variable
  `noImplicitAny` inference branches.

Unsupported branches fail explicitly; no placeholder success is returned.
