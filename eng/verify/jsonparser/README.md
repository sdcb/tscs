# JSON parser verifier

Apache-2.0 modifications: standalone differential verifier for the migrated JSON and JSONC parser slice.

`JsonParserVerifier` builds the real `TypeScriptCS.Core` project in Release mode and parses source
files through the production `Parser.ParseSourceFile(..., ScriptKind.JSON)` entry point. Its exact
`InternalsVisibleTo("JsonParserVerifier")` declaration lives with the JSON parser module. The
verifier compares the production output with a temporary Go module that imports the read-only
microsoft/TypeScript v7.1.2 parser at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

The comparison covers the complete pre-order AST, node kind and depth, UTF-8 byte positions,
node flags, token flags, decoded literal and identifier text, node/text/identifier counts,
statements-list bounds, script metadata, parent identity, unique node identity, and diagnostic
codes, UTF-8 ranges, message keys, related information, and ordering. Fixtures include nested
objects and arrays, comments, Unicode text, numeric and literal forms, multiple top-level
expressions, single quotes, unquoted keys, missing delimiters and values, trailing commas,
elisions, spreads, escaped keywords, and scanner diagnostics on both the initial token and later
tokens in JSONC comments and strings.

Every fixture enters through `Parser.ParseSourceFile(..., ScriptKind.JSON)` and is validated
through `SourceFile.Diagnostics()`. The verifier checks diagnostic file attachment, related-diagnostic
file attachment, ordering, and fresh diagnostic identity across separate parses without reading
parser-private diagnostic storage.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/jsonparser/JsonParserVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/jsonparser/bin/Release/net11.0/JsonParserVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Pass `--upstream` to select another read-only `tsc/internal` checkout when the portable
`.reference/TypeScript/tsc/internal` path is not populated. The Go oracle runs with
`GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`.

The verified JSONC boundary covers comments, nested object and array literals, object spread and
shorthand recovery, literal and keyword expressions, unary, binary, conditional, parenthesized,
and computed-name expressions, and syntax, scanner, and validation diagnostics attached through the
shared source-file completion path. JavaScript-only value forms that need neighboring slices,
including function/class/arrow expressions, accessor and method bodies, call arguments, decorators,
and template expressions, fail explicitly instead of synthesizing partial AST nodes.
