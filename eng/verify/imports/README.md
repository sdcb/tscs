# Import and export declaration parser verification

This verifier exercises `Parser/Parser.Imports.cs` and
`Parser/Parser.Exports.cs` through the real `TypeScriptCS.Core` project. It
builds the locked upstream Go parser as a temporary offline module, compares
serialized AST snapshots, and checks every child-parent link plus UTF-8 byte
offsets.

The verifier builds `ImportsVerifier` with its own exact `InternalsVisibleTo`
entry in `src/TypeScriptCS.Core/VerificationAccess.cs`, so it can exercise
internal parser types without borrowing another verifier's assembly name.

The fixture set covers side-effect, default, named, alias, trailing-comma,
empty named, namespace, mixed default/named, mixed default/namespace, type-only
declarations and specifiers, string export names, phase modifiers, escaped
contextual keywords, JSDoc marker flags, UTF-8 identifiers and comments, ASI at
EOF, modifier-bearing imports parsed through the shared modifier parser,
import-equals declarations with external module references and entity names,
expression module specifiers, and import attribute clauses (including empty,
multiline, trailing-comma, type-only, expression-valued, and UTF-8 forms).
Export fixtures cover local, aliased, empty, trailing comma and re-export
lists; keyword and string module export names; type-only declarations and
specifiers; namespace re-exports; `export as namespace`; ambient modifiers;
JSDoc; `export default` expressions; and `export =` assignments, plus named,
namespace, type-only, multiline, empty, and UTF-8 import-attribute clauses.
Eager JSDoc fixtures cover TypeScript `@see` declarations, JavaScript plain
descriptions, `@import` tags carrying import attributes (including JavaScript
side-effect `@import` tags), and an eagerly reported JSDoc diagnostic; the
verifier compares their production statement ASTs, eager JSDoc attachment
count, cached JSDoc node trees, and JSDoc diagnostics with Go.

Both slices use the real mainline `ParseBracketedList`, `ParseSemicolon`,
`ParseModifiersEx`, `ParseExpression`, `ParseEntityName`, `WithJSDoc`, and
`CheckJSSyntax` implementations, delegate import attributes to the shared
`ParseImportAttributes`/`ParseImportAttribute` operations, and keep optional
compatibility delegates only as entry-parser overrides. List snapshots compare
Go's nil versus non-nil node slice distinction for empty named lists, and
type-only snapshots use the shared
`NodeAccessors.IsTypeOnly` utility. Plain and diagnostic-producing JavaScript
fixtures run through the real `ParseSourceFile` entry and compare JavaScript
diagnostic codes and UTF-8 ranges with Go. Malformed import/export fixtures also
run through the real `ParseSourceFile` entry and compare recovered statement
ASTs plus the ordered production parse diagnostics (code, UTF-8 start, and end)
against Go; cases cover missing/double commas, missing semicolons and `from`
clauses, invalid bindings, multiple diagnostics per statement, and multi-byte
offsets. Attribute recovery cases cover assertion replacement diagnostics,
missing colons, and missing closing braces. Remaining out-of-slice forms such
as export type aliases fail with `NotSupportedException`.

From the repository root:

```powershell
dotnet build eng/verify/imports/ImportsVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/imports/bin/Release/net11.0/ImportsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Pass `--upstream` pointing to the read-only `tsc/internal` directory when the
upstream checkout is elsewhere. The Go module is generated in a uniquely named
temporary directory and removed before exit. The verifier sets
`GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`.
