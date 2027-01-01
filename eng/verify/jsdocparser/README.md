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
diagnostics.

## Wiring into the source parser

The parser now registers `Parser.ParseJSDocForNode` with `Ast.SetParseJSDocForNode` from its static
constructor, matching upstream's package initializer. In this slice, `Parser.Source.WithJSDoc` and the
neighboring declaration slices that defer eager attachment are intentionally unchanged.

1. Port upstream `withJSDoc` into `Parser.Source.WithJSDoc`, reusing `ParserUtilities.GetJSDocCommentRanges`
   and the already-ported `ParseJSDocComment` method. Apply the existing TypeScript lazy flags as the current
   method does, then for JavaScript (or TypeScript with `@see`/`@link`) reset `HasDeprecatedTag`, parse each
   range, set each root node's `Parent`, update `pos = parsed.End()`, set `NodeFlags.HasJSDoc` and
   `NodeFlags.PossiblyContainsDeprecatedTag`, and append `(node, jsdocs)` to `_jsdocInfos` so
   `CreateJSDocCache` publishes the result.
2. After the JavaScript reparser slice is available, invoke upstream `reparseTags(node, jsdocs)` at the same
   point before recording `_jsdocInfos`. That step hosts type/parameter/returns/template tags on JavaScript AST
   nodes and creates unhosted `@typedef`, `@callback`, and `@import` declarations; it is separate from parsing
   the JSDoc tree verified here.
3. Replace the explicit unsupported checks in `Parser.Imports.ApplyDeclarationJSDoc` and
   `Parser.Variables.ApplyVariableJSDoc` with the unified attachment method, and set `WithJSDocDelegate` from
   `InitializeEntryParserHooks` for slices that use that seam. This makes imports, exports, variable statements,
   and top-level expression statements share the same upstream behavior.

Known boundary inherited from neighboring parser slices: valid JSDoc syntax and the error paths exercised above
are verified, while malformed inputs that reach the still-unintegrated general `Parser.ParseExpected` diagnostic
boundary fail explicitly instead of recovering. Template-literal types also remain limited by the existing
`Parser.Types` slice. Neither limitation is bypassed with synthetic nodes in this verifier.
