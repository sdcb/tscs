# Checker SourceChecking

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This slice connects the real `Checker.Program` binding context to the upstream
`checkSourceFile` and `checkSourceElement` traversal order. It dispatches
`let`/`const` variable statements, blocks, expression and empty/debugger
statements, `if`/`else`, control-flow statements owned by `Checker.StatementChecking`,
functions and deferred function expressions/arrows, interfaces, type aliases,
classes, enums and enum members, module/namespace declarations, imports,
exports, and the migrated expression/type/JSDoc slices. Variable declarations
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
dispatch, including function bodies. `ThisKeyword` and `SuperKeyword`
expressions dispatch through the shared `Checker.Expressions` worker into the
landed `Checker.ThisExpressions` checks, while direct `super()` invocations
remain an explicit `Checker.Invocation` boundary.

Type-node dispatch follows the upstream `checkSourceElementWorker` order and
reuses the landed slices instead of defining a second type resolver. Primitive
keywords and literal types preserve Go's no-op source-element behavior.
`TypeReference` delegates to `Checker.Declarations` (`CheckTypeReferenceNode`
through the existing grammar, type-argument traversal, constraint and
deprecation path), `TypeQuery` and `TypeOperator` use the shared `Checker.TypeNodes`
and grammar implementations, and composite types recurse through
`CheckSourceElement` at their upstream positions. Function/constructor types,
tuples, named tuple members, infer nodes, indexed-access types, mapped types,
and type parameters reuse the existing `Declarations`, `InterfaceChecking`, and
`TypeNodes` entries. This closes the `KindTypeReference`, `KindNumberKeyword`,
and `KindStringKeyword` dispatch blockers reached through source checking while
preserving explicit failures for unported type-node families such as predicates,
template literal types, import types, and `this` types.

`CheckSourceFile`/`CheckSourceElements`/`CheckSourceElement` preserve per-file
checked state, current-node restoration, source order, deferred diagnostic
production, constant-branch reachability diagnostics, and the upstream
separation between declaration checking and unused checks. Once type checking
completes, the unused phase invokes `Checker/UnusedChecking`-
`CheckUnusedIdentifiers(links.IdentifierCheckNodes)` under the upstream
`unusedChecked` per-file guard for non-declaration files when
`noUnusedLocals`, `noUnusedParameters`, or the suggestion collection activates
it. Failed checks restore the type-resolution stack to its entry depth so an
explicit unsupported error does not poison a retry with synthetic circularity
state.
`CheckSourceFileAndGetDiagnostics` is the local companion entry because
`Checker.GetDiagnostics` remains owned by `Checker/Diagnostics`.

## Explicit dependency boundaries

This slice supports `let`/`const` variable statements (annotated or inferred),
blocks, primitive-condition `if`/`else` nesting including block-scoped
declaration grammar diagnostics, empty/debugger and expression statements whose
expressions are supported by the current expression slice, ordinary function
declarations and deferred function expressions/arrows, interfaces and type
aliases, classes and supported members, enums and enum members,
module/namespace declarations, import declarations, export
declarations/assignments and external-module export checking, and control-flow
statements supported by `Checker.StatementChecking`. Source-element dispatch
also handles primitive/literal type keywords, named type references, type
queries, function/constructor types, type literals, arrays, tuples, unions,
intersections, parenthesized/optional/rest/conditional types, type operators,
infer and named-tuple nodes, indexed-access and mapped types, and type
parameters through the shared checker slices. It explicitly throws
`NotSupportedException` for:

- source-element kinds outside the dispatch, including import-equals and
  namespace-export declarations;
- `var`, `using`, and `await using` declarations, plus unmigrated
  `noImplicitAny` control-flow auto typing;
- callable, Promise, object, and enum truthiness analysis for conditions;
- grammatically valid variable-statement modifiers other than `export` and
  `declare`; unsupported JSDoc resolution paths; ambient source-file grammar
  diagnostics; unsupported deferred-node kinds and interface variance marker
  checks;
- unported StatementChecking/Flow dependencies, including non-array/non-string
  iterables, async iteration, binding-pattern loop/catch declarations, unmigrated
  loop-variable inference, switch-clause/exhaustiveness flow, structured
  property/discriminant narrowings, and unsupported call-effect paths;
- unported function, interface, type-alias, import, export, class, enum, module,
  expression, type, and diagnostics dependencies (including class JSDoc,
  class type-parameter constraints/defaults, decorators, async/generator members,
  direct `super()` invocations, and unsupported class member kinds);
- type-predicate, template-literal-type, import-type, and `this`-type source
  checking until their shared type-node implementations land;
- renamed binding elements and cancellation.

Unsupported paths never silently skip checking or return partial success.
