# JSX parser verifier

This verifier builds the real `TypeScriptCS.Core` project in Release mode and compiles a small
standalone executable that references it. Its `ParseJsxVerifier` assembly name has a dedicated
`InternalsVisibleTo` entry in the Core verification access file, so the verifier exercises the
actual internal `Parser`, `Scanner`, and `NodeFactory` implementations without test doubles or
source copies.

The verifier sends every JSX/TSX input to a read-only Go overlay test in the locked
microsoft/TypeScript v7.1.2 `internal/parser` package at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. The oracle calls
`parseJsxElementOrSelfClosingElementOrFragment` with the same initial scanner state as the C#
direct entry, so no synthetic wrapper source or offset normalization is involved. The C# side
calls `ParseJsxElementOrSelfClosingElementOrFragment` directly and compares the complete pre-order
tree for valid and recovered malformed inputs:

- Node kind and order.
- UTF-8 byte positions and ends.
- Node flags and token flags.
- Identifier, namespaced-name, literal, and JSX text values, including the all-whitespace flag.
- Child counts and recursive structure.

Seven malformed inputs also compare the production parser diagnostics in order: every diagnostic
code, UTF-8 byte position, and UTF-8 byte end from `Parser.ParseDiagnostics` must match the Go
`p.diagnostics` slice, including duplicate suppression and recovery continuation. The recovered
JSX/TSX tree and final parser/scanner state are compared as well, covering token position, scanner
token ranges and flags, context and source flags, `HasParseError`, identifier/node/text counters,
and the recovered tree shape.

The verifier also checks reference identity, child parent pointers, node end positions, the next
parser token, identifier/await state, context-flag propagation, and the internal
expression/type-argument/dot-side delegate routing. Complex
expressions remain delegated to the shared expression parser; the current default reuses the
integrated binary expression slice, while generic TSX type arguments remain an explicit
neighboring-slice gap.

From the repository root, build the main project in Release mode and run the verifier:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/parsejsx/ParseJsxVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/parsejsx/bin/Release/net11.0/ParseJsxVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The Go oracle uses the cached Go 1.27.4 toolchain with `GOWORK=off`, `GOPROXY=off`, and a
temporary module that is removed after the run. Pass `--upstream` to select another read-only
checkout when the portable `.reference/TypeScript/tsc/internal` path is not populated.
