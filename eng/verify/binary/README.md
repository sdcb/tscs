# Binary-expression parser verification

This verifier references the real mainline `TypeScriptCS.Core` project through
an exact `InternalsVisibleTo` grant for assembly `BinaryVerifier`, without a
substitute scanner, factory, or AST. Its `verify.json` manifest declares the
offline upstream and Go requirements for `eng/verify/run.ps1`. It
drives both the direct `ParseBinaryExpressionOrHigher(OperatorPrecedence)`
entry, which calls the real `ParseUnaryExpressionOrHigher()` and `ParseType()`
production paths, and the explicitly injected operands, types, JavaScript
syntax, and CommonJS hooks implemented with the real `Scanner` and
`NodeFactory`.

All 66 upstream AST and diagnostic cases run through the direct entry, covering
ordinary and literal operands, unary and update expressions, exponentiation,
member access, non-null assertions, parenthesized expressions, calls, `as`,
`satisfies`, and type assertions. Two JavaScript cases cover binary expressions
whose operands call `require(...)`. Explicit dependency injection remains tested
separately for callback ordering, JavaScript-only boundaries, contract
validation, and CommonJS indicator handoff.

The direct entry calls the real `internal Node ParseUnaryExpressionOrHigher()`
and `internal Node ParseType()` signatures from the mainline Primary and Types
slices.

Direct-entry and injected-`MakeBinaryExpression` checks verify that JavaScript
binary nodes reuse the mainline CommonJS indicator checker, retain the exact
indicator node identity for `module.exports = ...`, and preserve the existing
indicator early-return path. The verifier's injected hook now delegates to the
real parser implementation instead of rejecting JavaScript input.

The Go oracle directly imports the locked upstream parser at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. It wraps each expression in a
variable declaration or a `for` initializer, extracts the real upstream
initializer subtree, and returns every node's kind, UTF-8 byte range, flags,
token flags, text, unary operator, child order, and parse diagnostics. The C#
verifier compares that projection with the binary slice's AST without
suppressing differences.

Invalid exponentiation cases are driven through the direct production entry.
Their parser diagnostics are read from `Parser.ParseDiagnostics` and compared
with the Go parser's diagnostics for exact count, numeric code, UTF-8 byte
range, and sequence order. The same cases also compare the recovered AST and
final token boundary with Go, covering leading comments, multi-byte UTF-8,
multiple diagnostics in one expression, and `await` under an async-function
wrapper.

Coverage includes mixed precedence, left- and right-associative operators,
greater-than token rescanning, unary and parenthesized operands, `in` context,
line breaks, Unicode escapes, comments and JSDoc trivia, UTF-8 byte offsets,
literal token flags, `as` and `satisfies`, callback ordering, and differential
diagnostics for invalid exponentiation left operands.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/binary/BinaryVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/binary/bin/Release/net11.0/BinaryVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The Go command is run offline with `GOPROXY=off`, `GOWORK=off`, and
`GOTOOLCHAIN=go1.27.4`. Temporary oracle files are created outside the
repository and removed before the verifier exits.
