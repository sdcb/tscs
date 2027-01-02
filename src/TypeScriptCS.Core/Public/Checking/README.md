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
current production source-checking slice supports `let` and `const` variable
statements (annotated or inferred, with supported `declare` and `export`
modifiers), blocks, primitive-condition `if`/`else`, empty statements,
expression statements over the migrated expression slices including object and
array literals, ordinary function declarations supported by
`Checker.Functions`, interfaces and type aliases supported by
`Checker.InterfaceChecking`, import declarations and export declarations or
assignments supported by `Checker.ModuleChecking` and
`Checker.ExportChecking`, external-module export checking, ambient
variable-initializer grammar, and JSDoc comment and link checking. Under the
fixed strict options, ordinary unannotated `let` and `const` declarations with
supported initializers use the normal Go-compatible inference path: `let`
widens fresh literals, while `const` preserves them. The genuine
`noImplicitAny` `AutoType` branches (uninitialized or direct-null/undefined
non-const declarations) and `AutoArrayType` branch (empty array initializers)
remain explicit production boundaries, as do classes, enums, loops, `var` and
`using` declarations, and other unmigrated statement or declaration families.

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
explicit argument is rejected. `@ts-ignore`, `@ts-expect-error`, `@ts-check`,
`@ts-nocheck`, and triple-slash file/type/lib references are explicit
unsupported boundaries. JSDoc comments on supported source elements are
checked through the migrated production `Checker/JSDocChecking` slice at the
upstream `checkSourceElementWorker` position, including inline `@link`,
`@linkcode`, and `@linkplain` reference resolution. Unported function,
interface, type-alias, import, and export dependencies, unsupported deferred
node and variance checks, ambient source-file grammar diagnostics,
`checkUnusedIdentifiers`, and other unmigrated checker branches remain
explicit checker boundaries until their production slices are migrated.
