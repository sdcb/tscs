# AST accessors generator

`generators/AstAccessors` reads the read-only upstream Go files
`internal/ast/ast.go` and `internal/ast/ast_generated.go` and the existing
`generators/Ast/Generated/ast-schema.json`. It generates three C# files directly
under `src/TypeScriptCS.Core/Ast`:

- `Accessors.ReadOnly.g.cs`: `NodeAccessors`, the shared read-only dispatch for
  `Name`, `Text`, `Modifiers`, `ModifierFlags`, `Type`, `Expression`, list and
  child accessors, and the generated `*Data` base-interface selectors.
- `Accessors.Casts.g.cs`: `NodeCasts`, all generated `As*` type-discrimination
  methods with the exact permitted kinds, including multi-kind aliases such as
  `BindingPattern`, `Token`, and `KeywordTypeNode`.
- `Accessors.Guards.g.cs`: structural `Ast.Is*` predicates from `ast.go` that
  are not already emitted by the AST node generator.

The emitter consumes the parsed Go switch cases and dispatch tables rather than
duplicating their lists by hand. It rejects unknown Go return shapes, missing
dispatch entries, and schema count mismatches. The existing generated node
files and `Node.cs` are never modified.

Run from the repository root, using the pinned upstream tree:

```powershell
dotnet build generators/AstAccessors/AstAccessors.csproj -c Release -m:1 -nr:false
dotnet generators/AstAccessors/bin/Release/net11.0/TypeScriptCS.AstAccessors.Generator.dll generate --source .reference/TypeScript/tsc/internal/ast
dotnet generators/AstAccessors/bin/Release/net11.0/TypeScriptCS.AstAccessors.Generator.dll check --source .reference/TypeScript/tsc/internal/ast
```

`Text()` preserves the Go switch's byte-backed string values and JSDoc array
joining; `Decorators()` preserves nil versus empty-array behavior and reuses the
input array when every element is kept. `NodeAccessors` and `NodeCasts` are
static helper classes so derived node properties such as `Identifier.Text` do
not collide with base accessors.

The shared `Symbol()`, `LocalSymbol()`, `Locals()`, `JSDoc()`, and `EagerJSDoc()`
selectors from `ast.go` remain outside this read-only slice: the generated node
classes currently defer the backing `Symbol`, `SymbolTable`, and flow fields,
and `SourceFile` JSDoc caches are not yet ported. Write-access classification
(`IsWriteAccess*` and `GetDeclarationName`) belongs with the binder/checker
slice rather than structural node discrimination.

`AsMutable()` is also excluded because it returns a mutable view and is outside
the read-only contract. The 196 generated casts include `AsNode` and every
concrete or synthetic cast in the pinned upstream files.
