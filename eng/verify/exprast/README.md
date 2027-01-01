# Expression utility verifier

This standalone verifier checks the node-based expression utilities in
`src/TypeScriptCS.Core/Ast/ExpressionUtilities.cs` against the real Go AST
package from microsoft/TypeScript v7.1.2. It builds the main
`TypeScriptCS.Core` project in Release mode and constructs nodes with the real
`NodeFactory` on both sides.

The Go oracle is compiled from a temporary module with an offline `replace`
directive pointing at the read-only upstream tree. A temporary Go overlay adds
one verification-only wrapper for the unexported `getOperator` function without
writing to the upstream directory. The verifier expects Go 1.27.4 to be
available locally and runs Go with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and
`GOPROXY=off`.

Run it from the repository root:

```powershell
dotnet build eng/verify/exprast/ExprAstVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet run --project eng/verify/exprast/ExprAstVerifier.csproj -c Release --no-build -- --upstream .reference/TypeScript/tsc/internal
```

`--upstream` accepts either `tsc/internal` or `tsc/internal/ast`. When omitted,
the verifier checks `.reference/TypeScript/tsc/internal` and the sibling
`../upstream/tsc/internal` layout.

The verifier compares `GetOperator`, `GetExpressionPrecedence`,
`GetLeftmostExpression`, and `GetTypeNodePrecedence`, including all precedence
branches and the unhandled type-node panic message. It also compares optional
chain predicates, all outer-expression masks for representative expression
kinds, nested skipping behavior, node-based expression predicates, and the
common node accessors used by those utilities.

The project builds `ExprAstVerifier` with its own exact `InternalsVisibleTo`
entry in the Core verification access file, so it can exercise the internal AST
API without borrowing another verifier's assembly name.
