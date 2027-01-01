# JSX parser verifier

This verifier builds the real `TypeScriptCS.Core` project in Release mode and compiles a small
standalone executable that references it. Its `ParseJsxVerifier` assembly name has a dedicated
`InternalsVisibleTo` entry in the Core verification access file, so the verifier exercises the
actual internal `Parser`, `Scanner`, and `NodeFactory` implementations without test doubles or
source copies.

The verifier sends valid JSX/TSX inputs to a generated Go oracle that imports the locked
microsoft/TypeScript v7.1.2 Go parser at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. The oracle parses a wrapped variable initializer and
normalizes every UTF-8 byte offset back to the JSX expression origin. The C# side calls
`ParseJsxElementOrSelfClosingElementOrFragment` directly and compares the complete pre-order tree:

- Node kind and order.
- UTF-8 byte positions and ends.
- Node flags and token flags.
- Identifier, namespaced-name, literal, and JSX text values, including the all-whitespace flag.
- Child counts and recursive structure.

Seven malformed inputs also compare the first Go diagnostic's code and UTF-8 byte range with the
diagnostic thrown at the C# parser's current explicit diagnostic boundary. This verifies the
selected error call sites without claiming that diagnostic storage is integrated.

The verifier also checks reference identity, child parent pointers, node end positions, the next
parser token, identifier/await state, context-flag propagation, and the internal
expression/type-argument/dot-side delegate routing. Complex
expressions remain delegated to the shared expression parser; the current default reuses the
integrated binary expression slice, while generic TSX type arguments and full diagnostics remain
explicit neighboring-slice gaps.

From the repository root, build the main project in Release mode and run the verifier:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/parsejsx/ParseJsxVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/parsejsx/bin/Release/net11.0/ParseJsxVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The Go oracle uses the cached Go 1.27.4 toolchain with `GOWORK=off`, `GOPROXY=off`, and a
temporary module that is removed after the run. Pass `--upstream` to select another read-only
checkout when the portable `.reference/TypeScript/tsc/internal` path is not populated.
