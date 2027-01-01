# AST node verifier

This verifier references the real `TypeScriptCS.Core` project from this
worktree together with `Program.cs`. Internal access is granted to the
`AstNodesVerifier` assembly by `Core/Ast/AstNodesVerification.cs`. It reads the upstream Go
`ast_generated.go` without modifying it and verifies:

- all 194 generated `New*` signatures and parameter names/order against the
  generated C# `NodeFactory`;
- constructor field-assignment order, `textCount` effects, default token
  creation, and post-`NewNode` flag mutations;
- all 167 `ForEachChild` field visitation orders against the generated C#
  overrides, including the dynamic `JSDocParameterOrPropertyTag` branches;
- all 167 `Update*` signatures and 192 `Clone` overrides, including update
  identity fast paths, `core.Same` slice identity/empty-slice behavior, hook
  order, flags/loc propagation, variant kinds, and clone allocation counts;
- all 167 `VisitEachChild` overrides and visitor dispatch order, including
  `NodeVisitor` lifting/flattening, list loc preservation, required-child
  failures, hook overrides, `IsNameFirst` branches, and unchanged identity;
- the hand-written `SourceFile.VisitEachChild`/`VisitSourceFile` integration,
  its top-level statement and EOF hooks, required-child failures, metadata
  copying, and `SourceFile.Clone` dispatch through the `Node` interface;
- complete generated binder/flow/locals layout: `Symbol`, `LocalSymbol`,
  `Locals`, `NextContainer`, `FlowNode`, `EndFlowNode`, `ReturnFlowNode`, and
  `FallthroughFlowNode` properties on real interfaces/classes, including the
  generated `SourceFile` binder-field partial and clone non-copy semantics;
- runtime behavior for all 167 token kinds, TokenFlags masks, hook timing,
  `NewNode`/`textCount` counts, multi-kind validation, list/array traversal,
  early stop, and JSDoc name-first/type-first ordering.

Run from the repository root:

```powershell
dotnet build eng/verify/astnodes/AstNodesVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/astnodes/bin/Release/net11.0/AstNodesVerifier.dll --upstream .reference/TypeScript/tsc/internal/ast
```

The verifier uses no reflection or dynamic code and keeps the upstream tree
read-only.
