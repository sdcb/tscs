# Import declaration parser verification

This verifier exercises only `Parser/Parser.Imports.cs` through the real
`TypeScriptCS.Core` project. It builds the locked upstream Go parser as a
temporary offline module, compares serialized AST snapshots for common import
forms, and checks every child-parent link plus UTF-8 byte offsets.

The verifier assembly reuses the existing `ParserVerifier` friend identity so
it can exercise internal parser types without changing Core verification access.

The fixture set covers side-effect, default, named, alias, trailing-comma,
empty named, namespace, mixed default/named, mixed default/namespace, type-only
declarations and specifiers, string export names, phase modifiers, escaped
contextual keywords, JSDoc marker flags, UTF-8 identifiers and comments, ASI at
EOF, modifier-bearing imports parsed through the shared modifier parser, and a
plain JavaScript import.

The production import slice calls the real mainline `ParseBracketedList` and
`ParseSemicolon` implementations. List snapshots also compare Go's nil versus
non-nil node slice distinction for empty named-import lists. Only the still
unintegrated JavaScript syntax checker is injected for the valid plain
JavaScript fixture. Explicit tests confirm malformed list/semicolon paths stop
at the shared diagnostics boundary and that import-equals, attributes,
assertions, arbitrary module-specifier expressions, eager JSDoc, and
JavaScript diagnostics fail with `NotSupportedException` when their required
operation is absent.

From the repository root:

```powershell
dotnet build eng/verify/imports/ImportsVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/imports/bin/Release/net11.0/ParserVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Pass `--upstream` pointing to the read-only `tsc/internal` directory when the
upstream checkout is elsewhere. The Go module is generated in a uniquely named
temporary directory and removed before exit. The verifier sets
`GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`.
