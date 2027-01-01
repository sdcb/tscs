# Checker SourceChecking

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This slice connects the real `Checker.Program` binding context to the upstream
`checkSourceFile` and `checkSourceElement` traversal order for top-level `let`
and `const` variable statements. Variable declarations continue through the
existing `Checker.Declarations` implementation, and initializer failures routed
through `TypeAssignabilityFailureSink` are reported into the shared
`Checker.Diagnostics` collection through the real assignability diagnostics
path.

`CheckSourceFile`/`CheckSourceElements`/`CheckSourceElement` preserve per-file
checked state, current-node restoration, source order, deferred diagnostic
production, and the upstream separation between declaration checking and
unused checks. `CheckSourceFileAndGetDiagnostics` is the local companion entry
because `Checker.GetDiagnostics` remains owned by `Checker/Diagnostics`.

## Explicit dependency boundaries

This slice supports unmodified top-level `let`/`const` variable statements and
empty statements. It explicitly throws `NotSupportedException` for:

- every other source-element kind, including functions, classes, interfaces,
  imports, exports, expression statements, blocks, and control flow;
- `var`, `using`, and `await using` declarations;
- statement modifiers, JSDoc checking, ambient source grammar diagnostics,
  unreachable-code diagnostics, deferred node checking, external-module export
  checking, renamed binding elements, `checkUnusedIdentifiers`, and cancellation.

Unsupported paths never silently skip checking or return partial success.
