# AST node verifier

This verifier compiles the real `src/TypeScriptCS.Core` sources from this
worktree together with `Program.cs`. It reads the upstream Go
`ast_generated.go` without modifying it and verifies:

- all 194 generated `New*` signatures and parameter names/order against the
  generated C# `NodeFactory`;
- constructor field-assignment order, `textCount` effects, default token
  creation, and post-`NewNode` flag mutations;
- all 167 `ForEachChild` field visitation orders against the generated C#
  overrides, including the dynamic `JSDocParameterOrPropertyTag` branches;
- runtime behavior for all 167 token kinds, TokenFlags masks, hook timing,
  `NewNode`/`textCount` counts, multi-kind validation, list/array traversal,
  early stop, and JSDoc name-first/type-first ordering.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/astnodes/AstNodesVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/astnodes/bin/Release/net11.0/AstNodesVerifier.dll --upstream .reference/TypeScript/tsc/internal/ast
```

The verifier uses no reflection or dynamic code and keeps the upstream tree
read-only.
