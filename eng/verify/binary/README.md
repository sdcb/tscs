# Binary-expression parser verification

This verifier compiles the real mainline `TypeScriptCS.Core` sources, including
`Parser/Parser.Binary.cs`, without a substitute scanner, factory, or AST. It
drives `ParseBinaryExpressionOrHigher` through explicitly injected operand,
type, JavaScript-syntax, and CommonJS callbacks implemented with the real
`Scanner` and `NodeFactory`.

The Go oracle directly imports the locked upstream parser at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. It wraps each expression in a
variable declaration or a `for` initializer, extracts the real upstream
initializer subtree, and returns every node's kind, UTF-8 byte range, flags,
token flags, text, unary operator, and child order. The C# verifier compares
that projection with the binary slice's AST without suppressing differences.

Coverage includes mixed precedence, left- and right-associative operators,
greater-than token rescanning, unary and parenthesized operands, `in` context,
line breaks, Unicode escapes, comments and JSDoc trivia, UTF-8 byte offsets,
literal token flags, `as` and `satisfies`, callback ordering, and explicit
diagnostic failures for invalid exponentiation left operands.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/binary/BinaryVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/binary/bin/Release/net11.0/BinaryVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The Go command is run offline with `GOPROXY=off`, `GOWORK=off`, and
`GOTOOLCHAIN=go1.27.4`. Temporary oracle files are created outside the
repository and removed before the verifier exits.
