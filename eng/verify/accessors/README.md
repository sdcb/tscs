# AST accessor verifier

This standalone verifier references the real `TypeScriptCS.Core` project and
exercises the generated shared accessors against real nodes created by
`NodeFactory`. It covers the Go switch branches, multi-kind casts, nil versus
empty collection behavior, modifier filtering and decorator identity, JSDoc
joining, base-interface data selectors, lazy child enumeration, structural
predicates, and exact invalid-kind diagnostics.

Run the generator check and verifier from the repository root:

```powershell
dotnet build generators/AstAccessors/AstAccessors.csproj -c Release -m:1 -nr:false
dotnet generators/AstAccessors/bin/Release/net11.0/TypeScriptCS.AstAccessors.Generator.dll check --source .reference/TypeScript/tsc/internal/ast
dotnet build eng/verify/accessors/TypeScriptCS.Accessors.Verify.csproj -c Release -m:1 -nr:false
dotnet eng/verify/accessors/bin/Release/net11.0/TypeScriptCS.Accessors.Verify.dll
```

The verifier is intentionally standalone because `eng/verify/run.ps1` is
outside this slice's file ownership. It can be added to that runner's project
table alongside the other offline verifiers when the runner is updated.
