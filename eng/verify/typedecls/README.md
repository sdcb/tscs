# Type declaration parser verification

This verifier compiles the real `TypeScriptCS.Core` project with
`Parser/Parser.TypeDeclarations.cs` and compares it with the read-only Microsoft TypeScript v7.1.2
Go parser at commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

The C# slice uses the production `Parser.Types` implementations of `ParseTypeParameters`,
`ParseObjectTypeMembers`, `ParseType`, and `ParseTypeLiteral`, the production `Parser.Source.WithJSDoc`,
and the production `ParseLeftHandSideExpressionOrHigher` entry for heritage clauses. Coverage includes type-alias
and interface declarations, declaration modifiers and JSDoc flags, generic declarations and
constraints/defaults, object type literals, interface properties, methods, call/construct/index
signatures, accessors, qualified and generic heritage references, call/optional/index heritage
expressions, JavaScript declaration diagnostics, and UTF-8 byte offsets.

The verifier uses the unique `TypeDeclsVerifier` assembly identity and checks production parser
paths directly. Every valid fixture is compared with the real Go AST and parser state, including
speculative node counts. Diagnostic fixtures compare the Go parser's diagnostics and JavaScript
diagnostics as separate ordered streams, checking every code and UTF-8 byte span, including
`TS1477` for `A<B>.C`, plus the recovered AST and full parser state. The C# side snapshots
`Parser.ParseDiagnostics` and `Parser.JSDiagnostics` directly so JavaScript declaration diagnostics
remain distinct while preserving Go's `HasParseError` behavior.

From the repository root:

```powershell
dotnet restore src/TypeScriptCS.Core/TypeScriptCS.Core.csproj --ignore-failed-sources -m:1 -nr:false
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release --no-restore -m:1 -nr:false
dotnet restore eng/verify/typedecls/TypeDeclsVerifier.csproj --ignore-failed-sources -m:1 -nr:false
dotnet build eng/verify/typedecls/TypeDeclsVerifier.csproj -c Release --no-restore -m:1 -nr:false
dotnet eng/verify/typedecls/bin/Release/net11.0/TypeDeclsVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The verifier creates a temporary Go overlay, runs the upstream parser test package with
`GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`, and removes the temporary overlay directory
after reading the oracle output. It compares AST fields, parser state, node and identifier counts,
parent identity, ordered parse and JavaScript diagnostic streams, and direct production parser entry
checks. The dedicated `TypeDeclsVerifier` internals grant lives
in `Parser/TypeDeclsVerificationAccess.cs`.
