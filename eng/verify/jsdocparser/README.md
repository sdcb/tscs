# JSDoc parser verification

Apache-2.0 modifications: independent verification harness for the TypeScriptCS JSDoc parser slice.
The implementation under test is derived only from microsoft/TypeScript v7.1.2 Go sources at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, especially
`.reference/TypeScript/tsc/internal/parser/jsdoc.go`, `parser/reparser.go`, and `parser/parser.go`.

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
eager `@see`/link cases, variable statements/declarations, trailing-EOF JSDoc), reparse clone trees, actual
parent kinds, JSDoc diagnostics, and reparse counts against the Go parser. Re-parsing fixtures cover hosted
`@type`, `@param`, `@returns`, `@this`, `@template`, `@satisfies`, visibility and override modifiers,
`@implements`, and `@extends` mutations plus unhosted `@typedef`, namespaced declarations, `@callback`,
`@overload`, `@import`, and `import()` types in typedefs.

## Wiring into the source parser

The parser registers `Parser.ParseJSDocForNode` with `Ast.SetParseJSDocForNode` from its static constructor,
matching upstream's package initializer. `Parser.Source.WithJSDoc` now preserves TypeScript lazy flags, eagerly
parses JavaScript and TypeScript `@see`/link comments, sets `HasJSDoc` and deprecated flags, records
`(node, jsdocs)` in `_jsdocInfos`, and returns the same array instance stored in the source cache. It reuses the
mainline `ParseDiagnostics` storage and `Mark`/`Rewind`/`LookAhead` state handling through `Parser.Diagnostics`.
`Parser.Variables.ApplyVariableJSDoc` now delegates directly to this production `WithJSDoc` path for variable
statements and individual variable declarations. For JavaScript, `WithJSDoc` invokes the ported `reparseTags`
pass before recording `_jsdocInfos`, preserving upstream occurrence order and node identity.

The reparsing port in `Parser/JSDoc/Parser.JSDoc.Reparser.Core.cs` and `Parser.JSDoc.Reparser.Hosted.cs` includes
upstream hosted and unhosted tag handling, deep-clone visitors, transformed identifiers, signature and type
literal rebuilding, JSDoc comment cloning, template type parameter collection, modifiers, heritage clauses, and
JSDoc namespace wrapping. Every top-level clone and mutation updates parents, flags, locations, and the mainline
CommonJS indicator in upstream order.

Known neighboring boundaries and verification accommodations:

1. `Parser.Source.CollectExternalModuleReferences` still rejects reparsed `JSImportDeclaration` nodes and literal
   import types in JavaScript files. For the five `@import`/`import()` fixtures in this verifier, the C# side
   runs the real parser through `FinishSourceFile` without that final collector so the generated AST, clones,
   flags, parents, counts, cache, and diagnostics can still be compared with Go. The production
   `ParseSourceFile` entry remains unmodified and will accept these files once the collector owner lands it.
2. Other `parse-js` probe failures belong to neighboring unsupported gates: CommonJS indicator checks,
   literal/external module reference collection, import attributes, decorators, and one residual
   `CheckJSSyntax` call site. Four additional `parse-js` mismatches are the pre-existing TypeScript-syntax-in-
   JavaScript diagnostic ordering/flag cases, not JSDoc reparsing.
3. Template-literal JSDoc types remain constrained by the existing `Parser.Types` slice. No unsupported path is
   replaced with synthetic output in this verifier.
