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
while `export` and `declare` proceed through declaration and shared external-module
checking and other modifiers whose semantics are not ported fail explicitly
instead of being ignored. Ambient variable initializers use the shared
`Checker.Grammar.CheckAmbientInitializer` implementation, and source files that
are external or CommonJS modules run `checkExternalModuleExports` plus
unused-identifier registration through the real checker state. Import
declarations, export declarations, and export assignments dispatch into the
landed `Checker.ModuleChecking` and `Checker.ExportChecking` entries; external
module export checking is owned by `Checker.ExportChecking`. Function, interface,
and type-alias declarations dispatch into the landed `Checker.Functions` and
`Checker.InterfaceChecking` slices; exported/default/declare modifiers and
overloads use the real function checks. Deferred function expressions and
arrow functions dispatch into `Checker.FunctionExpressions`, and return
statements in their block bodies use the shared return-expression path; other
type-parameter deferred nodes execute through the supported deferred-node path,
while unported variance marker checks fail explicitly. Class declarations and
enum declarations/members dispatch into the landed `Checker.ClassChecking` and
`Checker.Enums` slices, preserving upstream declaration, member, and enum-value
checking order. `CheckSourceElement` routes all statement kinds owned by
`Checker.StatementChecking` (blocks, conditionals, loops, switch/try/labels,
throw/with, expression/variable/return statements) to its real `CheckStatement`
dispatch, including function bodies.

`CheckSourceFile`/`CheckSourceElements`/`CheckSourceElement` preserve per-file
checked state, current-node restoration, source order, deferred diagnostic
production, constant-branch reachability diagnostics, and the upstream
separation between declaration checking and unused checks. Once type checking
completes, the unused phase invokes `Checker/UnusedChecking`-
`CheckUnusedIdentifiers(links.IdentifierCheckNodes)` under the upstream
`unusedChecked` per-file guard for non-declaration files. Failed checks restore
the type-resolution stack to its entry depth so an explicit unsupported error
does not poison a retry with synthetic circularity state.
`CheckSourceFileAndGetDiagnostics` is the local companion entry because
`Checker.GetDiagnostics` remains owned by `Checker/Diagnostics`.

## Explicit dependency boundaries

This slice supports `let`/`const` variable statements (annotated or inferred),
blocks, primitive-condition `if`/`else` nesting including block-scoped
declaration grammar diagnostics, empty statements, expression statements whose
expressions are supported by the current expression slice, ordinary function
declarations supported by `Checker.Functions`, interfaces and type aliases
supported by `Checker.InterfaceChecking`, import declarations and
export declarations/assignments supported by `Checker.ModuleChecking` and
`Checker.ExportChecking`, and external-module export checking over the shared
module symbol and export table, plus return statements and deferred function
expressions/arrows plus class declarations and enum declarations/members
supported by `Checker.ClassChecking` and `Checker.Enums`, and control-flow
statements supported by `Checker.StatementChecking`. It explicitly throws
`NotSupportedException` for:

- every other source-element kind, including module declarations, import-equals
  and namespace-export declarations;
- `var`, `using`, and `await using` declarations, plus `noImplicitAny`
  control-flow auto typing;
- callable, Promise, object, and enum truthiness analysis for conditions;
- grammatically valid variable-statement modifiers other than `export` and
  `declare`; unsupported JSDoc resolution paths; ambient source-file grammar
  diagnostics; unsupported deferred-node kinds and interface variance marker
  checks; unported StatementChecking dependencies (non-array iterables,
  binding-pattern loop/catch declarations, loop-flow fixed points); unported
  function, interface, type-alias, import, and export
  dependencies; unported class/enum dependencies such as class JSDoc,
  class type-parameter constraints/defaults, and unsupported class member
  kinds; renamed binding elements; and cancellation.

Unsupported paths never silently skip checking or return partial success.
