# AST Kind predicate verification

This verifier compiles `KindPredicates.cs` against the real generated `Kind.cs` and compares all 52 Kind-only predicates with the upstream Go implementation. It checks that its inventory covers every `(kind Kind) bool` and `(token Kind) bool` function in `internal/ast/utilities.go` and `internal/ast/ast_generated.go`, excluding only `IsClassMemberModifier` and `IsParameterPropertyModifier` because they depend on `ModifierFlags`. It extracts the selected Go functions, builds a temporary Go oracle, and compares its results for every `short` value from -32768 through 32767.

From the repository root on the `port/parse` worktree while the kinds slice is separate:

```powershell
dotnet build eng/verify/astkinds/AstKindVerifier.csproj -m:1 -nr:false
dotnet eng/verify/astkinds/bin/Debug/net11.0/AstKindVerifier.dll --upstream ../upstream/tsc/internal/ast
```

The project uses `src/TypeScriptCS.Core/Ast/Kind.cs` when present after integration. While the kinds slice is unmerged, it reads `../kinds/src/TypeScriptCS.Core/Ast/Kind.cs`; pass `-p:KindSource=<path>` to build to override that path.

Generated build outputs and the temporary Go oracle are disposable and are not committed. The verifier does not modify the upstream source tree or write to any other worktree.
