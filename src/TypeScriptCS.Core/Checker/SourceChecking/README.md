# Checker SourceChecking

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This slice connects the real `Checker.Program` binding context to the upstream
`checkSourceFile` and `checkSourceElement` traversal order for `let`/`const`
variable statements, flat and nested blocks, basic `if`/`else` statements,
empty statements, and supported expression statements. Variable declarations
continue through the existing `Checker.Declarations` implementation, including
unannotated `let`/`const` inference and constant template expressions. Initializer
failures routed through `TypeAssignabilityFailureSink` are reported into the
shared `Checker.Diagnostics` collection through the real assignability
diagnostics path. The shared `Checker.Grammar` implementation of
`checkGrammarForDisallowedBlockScopedVariableStatement` is used directly for
lexical declarations in disallowed single-statement positions and reports the
upstream TS1156 diagnostic through the same diagnostics collection. JSDoc
comments are checked at the start of `CheckSourceElementWorker` through the
shared `Checker.JSDocChecking` implementation, preserving the upstream position
before unreachable-code analysis and statement dispatch. Variable-statement
modifiers are validated at the upstream `checkVariableStatement` position by
the shared `Checker.Grammar.CheckGrammarModifiers` implementation: grammar
diagnostics remain in the shared collection and declaration checking continues,
while grammatically valid modifiers whose semantic checking is not ported fail
explicitly instead of being ignored.

`CheckSourceFile`/`CheckSourceElements`/`CheckSourceElement` preserve per-file
checked state, current-node restoration, source order, deferred diagnostic
production, constant-branch reachability diagnostics, and the upstream
separation between declaration checking and unused checks. Failed checks restore
the type-resolution stack to its entry depth so an explicit unsupported error
does not poison a retry with synthetic circularity state.
`CheckSourceFileAndGetDiagnostics` is the local companion entry because
`Checker.GetDiagnostics` remains owned by `Checker/Diagnostics`.

## Explicit dependency boundaries

This slice supports `let`/`const` variable statements (annotated or inferred),
blocks, primitive-condition `if`/`else` nesting including block-scoped
declaration grammar diagnostics, empty statements, and expression statements
whose expressions are supported by the current expression slice. It explicitly
throws `NotSupportedException` for:

- every other source-element kind, including functions, classes, interfaces,
  imports, exports, loops, returns, throws, and other control flow;
- `var`, `using`, and `await using` declarations, plus `noImplicitAny`
  control-flow auto typing;
- callable, Promise, object, and enum truthiness analysis for conditions;
- grammatically valid variable-statement modifiers whose semantic checks are
  not ported; unsupported JSDoc resolution paths; ambient source grammar
  diagnostics; deferred node checking; external-module export checking;
  renamed binding elements; `checkUnusedIdentifiers`; and cancellation.

Unsupported paths never silently skip checking or return partial success.
