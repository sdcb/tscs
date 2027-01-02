# Printer emit verifier

This offline differential verifier compares `TypeScriptCS.Printer.Emit.Printer`
against the real Go printer in microsoft/TypeScript v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). It parses each fixture with both
parsers, emits it with both printers, and compares the complete WTF-8/UTF-8
output byte for byte. It also compares `PrintHandlers` callback order,
`EmitContext` side-table behavior, and repeated `Emit` calls on one printer.

The covered printer slice directly prints JavaScript and TypeScript syntax for
identifiers, binding and property names, literals, expressions (including
functions, arrows, objects, arrays, templates, optional chains, classes, and
type assertions), variable and control-flow statements, import/export
declarations, namespaces/modules, import attributes, interfaces, type aliases,
enums, type parameters, function/constructor/tuple/mapped/conditional/template
types, type members, decorators, and declaration-file triple-slash directives.
Comments, detached and synthetic comments, Unicode/WTF-8 positions,
source-newline preservation, trailing-semicolon deferral, and ASCII escaping
options are included. Direct node printing through `Printer.Emit` is verified in
addition to whole-file printing.

Comment coverage includes copyright and pinned headers, detached comment
blocks, leading/trailing comments around tokens and list elements, shebangs,
declaration-file triple-slash directives, JSDoc-style filtering, Unicode and
WTF-8 comment ranges, blank-line preservation, and synthesized leading-comment
No-ASI chains. Transform-side comment behavior is checked by mapping a
synthesized cloned node to its original `CommentRange`; an unmapped synthesized
node is also checked to ensure no source comments or positions are invented.

Source-map coverage drives a real `SourceMap.Generator` through
`Printer.Write`, comparing the emitted text and every raw source-map field
against the Go printer. Cases cover UTF-8 byte offsets converted to UTF-16
source-map columns (including astral characters and lone-surrogate WTF-8
bytes), generated line/column tracking, comment mappings, brace token ranges,
node source-map ranges and suppression flags, inline sources, source roots,
CRLF output, `OmitBraceSourceMapPositions`, `PreserveSourceNewlines`,
`OmitTrailingSemicolon`, duplicate and direct-node maps, JSON source skipping,
and transformed cloned nodes that inherit ranges and comment ranges from their
originals. `PrintHandlers.MapSourcePosition` is verified for same-source
shifts, generated-only mappings (`ok=false`), mapped original sources, and
alternating original/mapped source registration.

JSX coverage includes elements, self-closing elements, fragments, generic tag
names, property and namespaced tag names, string/expression/element attribute
values, spread attributes, raw JSX text and entities, comments inside empty or
multiline expressions, preserved source newlines, CRLF/Unicode output, direct
JSX node dispatch, and JSX source maps. Attribute values and raw text are
compared byte for byte with the Go printer.

This is direct syntax printing. The printer preserves TypeScript syntax from
the supplied AST; it does not perform type erasure, downlevel transforms, or
other emit-stage lowering.

Unsupported nodes fail explicitly rather than falling back to approximate
output. Remaining gaps are JSDoc comment AST emission, generated name/helper
substitution, and transformation-only nodes. Printer source-map
name emission remains TODO upstream. JSDoc type wrappers are printed when
reached as type nodes. The fixtures use `ScriptKind.TS` because the current
TypeScriptCS parser slice rejects the `ScriptKind.JS` CommonJS
module-indicator path; plain JavaScript fixtures still exercise the shared AST
printing paths.

The temporary Go module is created under ignored `.scratch/verify/` and uses
`replace` to read the locked Go module without modifying it. Run it through the
repository verifier runner:

```powershell
eng/verify/run.ps1 -Name printeremit -Configuration Release
```
