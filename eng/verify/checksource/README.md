# CheckSourceVerifier

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This verifier exercises `Checker/SourceChecking` through the real Program path.
It loads minimal `tsconfig.json` projects with the production ProgramGraph and
Checker.Program, creates a checker with `Checker.NewChecker`, and checks source
files through the real `Checker.GetDiagnostics` entry. Assignability failures flow
through `Checker.Declarations.TypeAssignabilityFailureSink` into the shared
`Checker.Diagnostics` collection and real relation diagnostic reporter.

The pinned Go oracle uses a temporary read-only overlay to call the real
`compiler.NewProgram`, `Program.GetTypeChecker`, and `Checker.GetDiagnostics`
for the same projects. Observations compare complete TS2322/TS2820/TS1313/TS2872/TS7027
and TS1156 diagnostics, including the integrated Go
`checkGrammarForDisallowedBlockScopedVariableStatement` path for lexical
declarations used directly as `if` statement bodies. Observations include
message identity, arguments, UTF-8 byte positions,
ordering, repeated checks, and multiple files. Unannotated declarations also
compare inferred type display, flags, object flags, and kind, including strict
`noImplicitAny` ordinary initialized locals. Source expression cases cover
resolved and unresolved identifier expressions with UTF-8 byte offsets. JSDoc
cases validate comment and inline-link checking at the upstream
`checkSourceElementWorker` position, and modifier cases compare illegal
variable-statement modifier diagnostics plus their following declaration
diagnostics against Go. Function, interface, and type-alias cases compare the
integrated `Checker/Functions` and `Checker/InterfaceChecking` source traversal,
including exported/default/declare function modifiers, overloads, function
expression/arrow deferred bodies, deferred type-parameter checks, class
declarations, and enum declarations/members. JSDoc links on classes resolve
prototype and inherited instance members through the shared class base-type
path before declaration dispatch. The inherited interface member link resolves
through the shared interface base-type path and is compared against strict Go
diagnostics in both check passes. Exported and ambient variable cases cover
`export`/`declare` modifiers, ambient initializers,
and the external-module export pass. C#-only checks cover explicit failure
boundaries, including grammatically valid modifiers whose semantics are not
ported, repeated failure consistency, and the failure-sink-to-diagnostics
bridge.
Type-node dispatch regression cases exercise `number` and `string` keyword
arguments and `TypeReference` arguments through real generic calls, comparing
the resulting diagnostics and repeated-check state with Go. The exact valid and
invalid generic-wrapper samples and the corpus generic construction with a
`TypeReference` argument are compared against strict Go diagnostics through
`Checker/NewExpressions`. The valid wrapper and corpus samples require empty
diagnostic lists, while the invalid wrapper requires TS2322 and must match the
complete Go snapshot, including the nested property relation message chain
(`Type 'string' is not assignable to type 'number'.`), across repeated checks.
Message chains are never normalized or exempted for these cases.
Control-flow statement cases compare the integrated `Checker/StatementChecking`
dispatch for loops, `switch`, `try`/`catch`/`finally`, `for...in`, `for...of`, and
function bodies, including the preserved `while` function-statement sample.
Multi-file Go differential cases exercise real import declarations (named,
namespace, default, and side-effect), missing exports and modules, named and
star re-exports, export defaults and `export =`, and external-module export
conflicts. Import-equals and namespace-export declarations remain explicit
unsupported boundaries until their checker entries land.
Module and namespace cases exercise module-body variable checking, dotted and
nested namespaces, the `module` keyword diagnostic, ambient module initializers,
and illegal nested ambient-module context through the real SourceChecking
dispatch into `Checker/ModuleDeclarations` and the shared module-block path.
Deferred call-expression cases cover TS2345/TS2554 argument failures, TS2552
spelling suggestions, TS2304 unresolved callees, TS2721/TS2722/TS2723 nullable
callees, and TS18046 unknown callees through the real `checkDeferredNode` path.
`Checker.GetSuggestionDiagnostics` enters the same source-checking path and runs
the wired `Checker/UnusedChecking` pass when the suggestion collection or unused
compiler options activate it. The preserved class-accessor sample (`class C {
get x(): number { return 1; } }` followed by `let x: number = 1;`) and the
preserved `suggestion-unused-check` sample are compared against real Go
`GetDiagnostics`, repeated `GetSuggestionDiagnostics`, and subsequent
`GetDiagnostics` observations. Module variants additionally assert TS6133 error
and suggestion routing. The former `checkUnusedIdentifiers` boundary checks have
been removed from the explicit boundary list. Failure isolation checks prove
that an unsupported file does not alter diagnostics or check state for another
file in the same Program.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checksource -UpstreamRoot ../upstream/tsc/internal
```
