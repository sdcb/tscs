# JSDoc parser verification

Apache-2.0 modifications: independent verification harness for the TypeScriptCS JSDoc parser slice.
The implementation under test is derived only from microsoft/TypeScript v7.1.2 Go sources at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, especially
`.reference/TypeScript/tsc/internal/parser/jsdoc.go` and `parser/parser.go`.

The verifier links the real `TypeScriptCS.Core` project and uses the exact
`InternalsVisibleTo("JSDocParserVerifier")` grant. It builds a throwaway Go module outside the repository,
replaces the TypeScript module with the read-only upstream `tsc` directory, and runs the locked Go parser as
the oracle. No upstream file is modified.

Run the framework-dependent check offline:

```powershell
pwsh eng/verify/run.ps1 -Name jsdocparser -UpstreamRoot .reference/TypeScript/tsc/internal
```

The fixtures compare JavaScript and TypeScript JSDoc trees node by node: kind, flags, UTF-8 byte positions,
comment and tag list ranges, scalar tag properties, parent indexes, text/link content, and diagnostics. Coverage
includes comment-only and multiline comments, CRLF and UTF-8 offsets, indentation, fenced code blocks, multiple
consecutive comments, `@type`, `@param`, `@returns`, nested object properties, optional/default parameters,
inline links, `@see`, `@template`, `@typedef`, `@callback`, `@overload`, `@import`, and malformed-comment
diagnostics. Whole-file JS and TS scenarios additionally run the production `Parser.ParseSourceFile` entry and
compare the complete AST, parse flags, UTF-8 offsets, source counts, JSDoc cache entries (including lazy TS and
eager `@see`/link cases and trailing-EOF JSDoc), JSDoc diagnostics, and reparse counts against the Go parser.

## Wiring into the source parser

The parser registers `Parser.ParseJSDocForNode` with `Ast.SetParseJSDocForNode` from its static constructor,
matching upstream's package initializer. `Parser.Source.WithJSDoc` now preserves TypeScript lazy flags, eagerly
parses JavaScript and TypeScript `@see`/link comments, sets `HasJSDoc` and deprecated flags, records
`(node, jsdocs)` in `_jsdocInfos`, and returns the same array instance stored in the source cache. It reuses the
mainline `ParseDiagnostics` storage and `Mark`/`Rewind`/`LookAhead` state handling through `Parser.Diagnostics`.

The remaining integration work is deliberately outside this source-method change:

1. Once the JavaScript reparser slice exists, invoke upstream `reparseTags(node, jsdocs)` in the JavaScript branch
   of `Parser.Source.WithJSDoc` before recording `_jsdocInfos`. That separate pass hosts type/parameter/returns/
   template tags on JavaScript AST nodes and creates unhosted `@typedef`, `@callback`, and `@import`
   declarations. The whole-file fixtures here use expression statements and imports for which that upstream pass
   performs no mutation, so they isolate eager parsing, attachment, counts, and diagnostics.
2. `Parser.Variables.ApplyVariableJSDoc` still has its explicit unsupported boundary for JavaScript variables
   and TypeScript variables carrying `@see`/link; this round's write authorization covers only JSDoc methods in
   `Parser.Source.cs`. Replacing that method with `WithJSDoc` would enable those remaining whole-file scenarios.
3. Template-literal JSDoc types remain constrained by the existing `Parser.Types` slice. No unsupported path is
   replaced with synthetic output in this verifier.
