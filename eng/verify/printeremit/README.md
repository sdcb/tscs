# Printer emit verifier

This offline differential verifier compares `TypeScriptCS.Printer.Emit.Printer`
against the real Go printer in microsoft/TypeScript v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). It parses each fixture with both
parsers, emits it with both printers, and compares the complete WTF-8/UTF-8
output byte for byte. It also compares `PrintHandlers` callback order,
`EmitContext` side-table behavior, and repeated `Emit` calls on one printer.

The covered printer slice emits JavaScript grammar for identifiers, binding and
property names, literals, expressions (including functions, arrows, objects,
arrays, templates, optional chains, and classes), variable statements, and
core control-flow statements. Comments, detached and synthetic comments,
Unicode/WTF-8 positions, source-newline preservation, trailing-semicolon
deferral, and ASCII escaping options are included.

Unsupported nodes fail explicitly rather than falling back to approximate
output. Remaining gaps are TypeScript type syntax (annotations, assertions,
generics, interfaces, and type aliases), JSX, import/export and module
declarations, declaration-file triple-slash directive emission, generated
name/helper substitution, and source-map generation (a non-null source-map
generator is rejected). The fixtures use plain JavaScript syntax parsed with
`ScriptKind.TS` because the current TypeScriptCS parser slice rejects the
`ScriptKind.JS` CommonJS module-indicator path.

The temporary Go module is created under ignored `.scratch/verify/` and uses
`replace` to read the locked Go module without modifying it. Run it through the
repository verifier runner:

```powershell
eng/verify/run.ps1 -Name printeremit -Configuration Release
```
