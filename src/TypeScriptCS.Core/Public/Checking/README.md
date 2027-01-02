# Preview single-file source checking

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The implementation follows only
the upstream Go sources under `.reference/TypeScript/tsc/internal`, especially
`compiler/program.go`, `compiler/checkerpool.go`, `checker/checker.go`,
`binder/binder.go`, `ast/diagnostic.go`, and `vfs/vfs.go`.

`TypeScriptCS.Public.Checking.SourceChecker` is a preview facade for one
TypeScript source file. It builds a real production `Program` over a private
read-only in-memory filesystem, obtains the real checker through
`Program.GetTypeChecker` (which binds through the production Binder), and calls
`Checker.CheckSourceFileAndGetDiagnostics`. The result also includes the
production Program binder diagnostics. No host file is read or written, and no
emit artifact is created.

The fixed preview options are `noLib: true`, `strict: true`, target ES2022,
module ESNext, module resolution Bundler, and no automatic type packages. The
current production source-checking traversal runs in source order through the
migrated checker slices. It accepts `let` and `const` variable statements
(annotated or inferred, with supported `declare` and `export` modifiers and
supported variable-binding forms), blocks, expression and empty/debugger
statements, `if`/`else`, `do`/`while`, `for`, `for...in`, `for...of`, labeled
`break`/`continue`, `with`, `switch`, `throw`, `try`/`catch`/`finally`, and
`return`; ordinary function declarations, function expressions and arrows,
interfaces, type aliases, class declarations and supported members, enums and
enum members, and module/namespace declarations; imports, exports, export
assignments, external-module export checking, ambient variable-initializer
grammar, and JSDoc comment and link checking. Supported expression and type
nodes reach the migrated declaration, inference, call, assertion, conditional,
indexed-access, mapped-type, relation, flow/narrowing, `in`/`delete`, and
`this`/`super` expression slices.

Under the fixed strict options, ordinary unannotated `let` and `const`
declarations with supported initializers use the normal Go-compatible inference
path: `let` widens fresh literals, while `const` preserves them. Identifier
references in the supported paths use the shared symbol resolver, so an
unresolved name can report `TS2304` while resolved locals check without it.
Support remains branch-specific: the checker is not complete, and one construct
can succeed while another construct in the same family reaches an explicit
boundary.

`SourceCheckResult.Status` distinguishes outcomes strictly:

- `Succeeded`: parsing, binding, and supported semantic checking completed with
  no syntax, binder, or semantic diagnostics.
- `SyntaxErrors`: the production parser reported diagnostics; semantic
  checking is not started.
- `SemanticErrors`: the source parsed and ran through the real Program and
  checker, which reported binder or semantic diagnostics.
- `Unsupported`: the requested script kind or a reached production branch is
  outside the preview slice. The result is never successful. It contains an
  `Unsupported` diagnostic with `Code == null`, plus any semantic diagnostics
  produced before a checker-side unsupported branch was reached.

Diagnostic ranges are half-open UTF-8 byte offsets into the original source
text. Syntax and semantic entries preserve TypeScript diagnostic codes,
categories, formatted English messages, related information, and production
ordering. An unsupported result without a more precise source location uses
the full source byte range; comment directives and reference directives use
their parsed directive range.

The preview supports `ScriptKind.TS` files (`.ts`, `.mts`, `.cts`, and unknown
extensions interpreted as TypeScript). Known non-TypeScript script kinds return
`Unsupported`; a file extension that selects a different script kind from the
explicit argument is rejected. Because the preview is single-file with
`noLib: true` and no automatic type packages, it does not load bundled library
declarations, `@types`, `node_modules`, or other project files.

Explicit unsupported boundaries include `var`, `using`, and `await using`;
the `noImplicitAny` `AutoType` (uninitialized or direct-null/undefined non-const
bindings) and `AutoArrayType` (empty-array initializer) branches; direct
`super()` invocations; comment directives `@ts-ignore`,
`@ts-expect-error`, `@ts-check`, and `@ts-nocheck`; and triple-slash
file/type/lib references. Unmigrated modifier and ambient grammar paths,
binding-pattern loop/catch paths, non-array/non-string iterable and async
iteration, source-element kinds outside the dispatch, and unported function,
interface, type-alias, import, export, class, enum, module, expression, type,
flow, relation, deferred-node, variance, and diagnostics branches also fail
explicitly. `Checker/SourceChecking` wires the unused-identifier phase after
type checking when `noUnusedLocals`, `noUnusedParameters`, or the suggestion
collection activates it; the fixed-option public check leaves those unused
flags unset and reads the error collection, so unused locals and parameters
are not reported by this facade. JSDoc comments on supported source elements are
checked through `Checker/JSDocChecking` at the upstream
`checkSourceElementWorker` position, including inline `@link`, `@linkcode`, and
`@linkplain` reference resolution; unsupported JSDoc resolution paths remain
explicit boundaries.
