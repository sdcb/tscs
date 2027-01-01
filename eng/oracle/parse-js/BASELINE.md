# JavaScript, JSX, and JSDoc baseline

Measured on 2027-01-02 with the locked microsoft/TypeScript v7.1.2 Go upstream
at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, the C# mainline parser in
this worktree (`72a1c10` plus this harness only; no production parser files were
changed), Go 1.27.4, and .NET 11 in Release mode. `TypeScriptCS.Core` and
`ParseJsCorpusProbe` built with zero warnings and zero errors using
`-m:1 -nr:false`.

## Reproduce

Run the portable default or pass an explicit locked upstream path:

```powershell
pwsh ./eng/oracle/parse-js/run-parse-js.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -MaxFailures 20 -MaxFieldDiffs 20 -ProgressEvery 50
```

Reports are written under `eng/oracle/parse-js/.scratch/reports/`. The generated
sample set for this baseline contains 776 files (86,806 bytes) with canonical
sorted manifest SHA-256
`9cda6b17fe7ccb5dfc5b860d1c668bb6714bfaca91cd9ac22ea09704a5964f26`.

## Extracted real sample set

| Source category | Files | Script kinds |
| --- | ---: | --- |
| `internal/fourslash/tests/*_test.go` | 739 | 718 `.js`, 15 `.jsx`, 3 `.mjs`, 3 `.cjs` |
| `parser_test.go` CommonJS cases | 20 | 17 `.js`, 1 `.mjs`, 2 `.cjs` |
| `parser_test.go` JSDoc reparse cases | 3 | `.js` |
| `parser_test.go` `@extends` heritage cases | 10 | `.js` |
| `FuzzParser` corpus | 3 | `.js` |
| `api/encoder/decoder_test.go` JSX metadata | 1 | `.jsx` |
| **Total** | **776** | **751 `.js`, 16 `.jsx`, 4 `.mjs`, 5 `.cjs`** |

The 739 fourslash units come from 501 distinct `*_test.go` files. Real upstream
`.jsx` markup is sparse: four `.jsx` samples contain JSX syntax (three fourslash
completion/tag samples plus the API decoder sample); the remaining `.jsx` units
are empty or trivial path-completion targets. All 16 `.jsx` samples pass.

Measured dialect coverage includes 70 `require(...)` uses, 86 `module.exports`
occurrences, 59 `exports.*` occurrences, 210 ES module import/export lines, 17
dynamic `import(...)` calls, 1 `import.meta`, 1 nullish-coalescing expression, 6
private-name `#` occurrences, 3 files with decorator-led lines, 6 async/await occurrences,
100 class declarations, 2 generator declarations, 11 template literals, 252
files with JSDoc comments, and 236 files with JSDoc tags. The most frequent tags
are `@property` (207), `@param` (177), `@type` (160), `@typedef` (85),
`@returns` (29), `@import` (24), `@template` (20), `@extends` (18), `@return`
(13), `@callback` (13), `@overload` (9), `@satisfies` (7), `@see` (5), and
`@override` (2). No sample contains optional chaining (`?.`).

## Observed results

The Go probe parsed all 776 files successfully, producing 14,195 preorder nodes
and 101 parse diagnostics. The C# comparison used the real mainline
`Parser.ParseSourceFile` entry through the dedicated `ParseJsCorpusProbe` IVT.

| Category | Files | Passed | Mismatched | Probe failures |
| --- | ---: | ---: | ---: | ---: |
| fourslash | 739 | 512 | 196 | 31 |
| parser-commonjs | 20 | 11 | 1 | 8 |
| parser-jsdoc | 3 | 0 | 3 | 0 |
| parser-jsdoc-augments | 10 | 3 | 7 | 0 |
| fuzz | 3 | 3 | 0 | 0 |
| api-decoder-jsx | 1 | 1 | 0 | 0 |
| **Total** | **776** | **530** | **207** | **39** |

| Extension | Files | Passed | Mismatched | Probe failures |
| --- | ---: | ---: | ---: | ---: |
| `.js` | 751 | 507 | 206 | 38 |
| `.jsx` | 16 | 16 | 0 | 0 |
| `.mjs` | 4 | 3 | 1 | 0 |
| `.cjs` | 5 | 4 | 0 | 1 |

C# succeeded (returned a source file) for 737 of 776 files. Every C# result that
returned was compared strictly against Go; 530 matched completely and 207 were
recorded as mismatches. The three `.js` fuzz samples match exactly.

## Current JavaScript support status

JavaScript parsing is already broad on the extracted corpus: 530 of 776 files
(68.3%) match Go across the complete preorder tree, UTF-8 byte ranges, flags,
script kind, and all diagnostic arrays. All 16 `.jsx` samples and all 3 fuzz
corpus samples pass. The remaining 246 failures cluster into four concrete
gaps rather than many unrelated syntax failures.

## Minimal gaps

1. **JavaScript JSDoc tag reparsing is the dominant gap: 203 of 207
   mismatches.** The C# `Parser.WithJSDoc` parses JSDoc comments and tags, but
   does not run the upstream `reparseTags` step that turns JSDoc declarations
   into host-AST nodes and modifiers. Go therefore returns `KindJSTypeAliasDeclaration`,
   `KindJSImportDeclaration`, `KindTypeParameter`, `KindTypeReference`,
   `KindImportType`, `KindTypeLiteral`, `KindTypeOperator`, `KindAsExpression`,
   `KindSatisfiesExpression`, and `KindOverrideKeyword` children where C# retains
   the plain JavaScript AST. Examples from the first differing node include 35
   `KindJSTypeAliasDeclaration -> KindVariableStatement` (plus 8 to
   `KindFunctionDeclaration` and 8 to `KindEndOfFile`), 11 `KindTypeParameter ->
   KindParameter`, and 8 `KindJSImportDeclaration -> KindEndOfFile`. All 3
   `parser-jsdoc` reparse cases fail, and 7 of 10 `@extends` heritage cases
   (all cases where Go attaches reparsed type arguments to the heritage type
   reference) fail. The minimal next slice is to connect the upstream
   `reparseTags`/reparser behavior for `@typedef`, `@import`, `@template`,
   `@type`, `@param`, `@extends`, `@override`, and `@satisfies` into
   `WithJSDoc`, including reparsed clones and JSDoc-derived diagnostics.

2. **CommonJS module-indicator detection accounts for 33 of 39 probe
   failures.** Twenty-five fourslash `.js` samples fail with
   `CheckCommonJSModuleIndicator is not integrated yet for JavaScript files.`
   Eight `TestCommonJSModuleIndicator` cases fail with `CommonJS
   module-indicator detection is not integrated in Parser.Entry. This
   JavaScript analysis slice is required after reparsing top-level await.`
   Those eight are the JSDoc `require(...)`-bearing cases and the top-level
   `await` cases (including `.cjs`). Of the 20 JavaScript-family CommonJS table
   cases, 11 pass, 1 mismatches (`@satisfies` host reparse), and 8 fail before
   returning a tree. The minimal next slice is to port upstream
   `findCommonJSModuleIndicator` and connect both the `CheckCommonJSModuleIndicator`
   gate and the `Parser.Entry` post-reparse lookup.

3. **Five adjacent JavaScript parser slices account for the other 6 probe
   failures.** Two samples fail with `Import attributes are outside the
   Parser.Imports slice.` (JSDoc `@import` with attributes); one fails collecting
   literal `import(...)` type references in JavaScript in `Parser.Source`; one
   hits the remaining `CheckJSSyntax is not integrated yet for JavaScript files.`
   gate; one needs decorator expressions from the modifiers slice; and one needs
   an arrow-function body from the function parser slice. These are small,
   localized integration points after the JSDoc reparser and CommonJS indicator
   slices.

4. **TypeScript syntax inside `.js` differs in 4 of 207 mismatches.** Four
   upstream diagnostic tests (`getJavaScriptCompletions_tsCheck_test`,
   `getJavaScriptSyntacticDiagnostics02_test`,
   `getJavaScriptSyntacticDiagnostics12_test`, and
   `getJavaScriptSyntacticDiagnostics13_test`) have the same broad node count
   but differ in error-node `NodeFlags`, parse-diagnostic ordering/count versus
   `jsDiagnostics` count, and codes such as 1003/1389 versus 8010. The minimal
   slice is to align `checkJSSyntax` attachment timing and error-node flag
   propagation for TypeScript-only syntax in JavaScript files.

The remaining diagnostic count differences are 10 files total: the four
TypeScript-syntax-in-JavaScript cases above and six JSDoc-diagnostic cases that
should be re-evaluated after the JSDoc reparser slice lands.

## Recommended next round

1. Port and wire the JavaScript JSDoc tag reparser (`reparseTags`) into
   `WithJSDoc`; this has the highest impact (203 mismatches plus related
   diagnostics) and will also exercise reparsed JSDoc-aware parser paths.
2. Implement `FindCommonJSModuleIndicator` and replace the explicit
   `CheckCommonJSModuleIndicator`/`FindCommonJSModuleIndicator` gaps for
   JavaScript; target the 33 probe failures in `parser-commonjs` and fourslash.
3. Close the remaining localized parser slices (import attributes, literal
   `import(...)` type references in JS, the remaining `CheckJSSyntax` call site,
   decorator expressions, and arrow-function bodies), then align the four
   TypeScript-syntax-in-JavaScript diagnostic/flag cases.
4. Extend the shared probe schema only when needed to compare
   `CommonJSModuleIndicator`, `ExternalModuleIndicator`, `ReparsedClones`, and
   JSDoc AST nodes directly; until then, full JSDoc-tree fixtures remain covered
   by `eng/verify/jsdocparser`.
