# PublicCheckVerifier

`PublicCheckVerifier` is the independent acceptance project for the preview
`TypeScriptCS.Public.Checking` API. Its unique assembly name matches its
directory and the precise `InternalsVisibleTo` grant in
`Public/Checking/AssemblyInfo.cs`.

The verifier calls `SourceChecker.CheckSourceFile` from a separate assembly
through the real `TypeScriptCS.Core` project reference. It compares ordinary
success, syntax-error, and semantic-error cases against the pinned Go
implementation at `.reference/TypeScript/tsc/internal` by building real
upstream Programs with `compiler.NewProgram` and calling
`GetSyntacticDiagnostics` and `GetSemanticDiagnostics`. Compared observations
include status, diagnostic code, category, UTF-8 byte start/end offsets,
formatted message, and related information.

Additional checks cover:

- explicit `Unsupported` classification for unsupported script kinds,
  `var` declarations, `noImplicitAny` `AutoType`/`AutoArrayType` branches,
  directives, and other unmigrated source or checker branches, with Go
  statuses recorded to show that these cases are preview boundaries;
- Go-positive exact differential cases for function declarations, `export`
  modifiers, object-literal diagnostics, JSDoc comments, tags, and inline
  links, and semantic diagnostics before formerly unsupported function
  declarations;
- strict `noImplicitAny` success checks for ordinary unannotated `let`/`const`
  initializers with inferred type and symbol-cache assertions, plus explicit
  `AutoType` and `AutoArrayType` boundary assertions against real Go Programs;
- syntax-first classification and preservation of semantic diagnostics emitted
  before a later unsupported branch;
- white-box friend assertions that successful and semantic results come from a
  bound production `SourceFile` owned by the real `Program`/`Checker`, while a
  syntax-error result has not started binding;
- exact UTF-8 ranges for Unicode syntax and semantic diagnostics, comment
  directives, and unsupported full-file ranges;
- immutable read-only result views, repeatability, argument validation, and
  absence of host filesystem files or directories at the requested virtual path.

Run from the repository root with the cached offline Go 1.27.4 toolchain:

```powershell
pwsh eng/verify/run.ps1 -Name publiccheck -UpstreamRoot .reference/TypeScript
```

The Go oracle receives temporary fixtures written by the verifier. The public
API itself receives only the in-memory source text and never observes those
temporary files.
