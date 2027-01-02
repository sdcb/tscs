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
diagnostics path.

`CheckSourceFile`/`CheckSourceElements`/`CheckSourceElement` preserve per-file
checked state, current-node restoration, source order, deferred diagnostic
production, constant-branch reachability diagnostics, and the upstream
separation between declaration checking and unused checks. Failed checks restore
the type-resolution stack to its entry depth so an explicit unsupported error
does not poison a retry with synthetic circularity state.
`CheckSourceFileAndGetDiagnostics` is the local companion entry because
`Checker.GetDiagnostics` remains owned by `Checker/Diagnostics`.

## Explicit dependency boundaries

This slice supports unmodified `let`/`const` variable statements (annotated or
inferred), blocks, primitive-condition `if`/`else` nesting, empty statements,
and expression statements whose expressions are supported by the current
expression slice. It explicitly throws `NotSupportedException` for:

- every other source-element kind, including functions, classes, interfaces,
  imports, exports, loops, returns, throws, and other control flow;
- identifier/name resolution in expression statements;
- `var`, `using`, and `await using` declarations, plus `noImplicitAny`
  control-flow auto typing;
- callable, Promise, object, and enum truthiness analysis for conditions;
- statement modifiers, JSDoc checking, ambient source grammar diagnostics,
  deferred node checking, external-module export checking, renamed binding
  elements, `checkUnusedIdentifiers`, and cancellation.

Unsupported paths never silently skip checking or return partial success.
