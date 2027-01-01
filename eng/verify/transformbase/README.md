<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
  Apache-2.0 modifications: documents the real-Go module syntax byte verifier.
-->
# ESNext module syntax verification

`TransformBaseVerifier` exercises the real `ModuleSyntaxTransformer`, which composes the existing
`TypeEraserTransformer` with `ESModuleTransformer` using one shared `EmitContext`. The Go oracle
runs the upstream `tstransforms.NewTypeEraserTransformer` followed by
`moduletransforms.NewESModuleTransformer` with the same `ModuleKindESNext` options and compares:

- exact emitted UTF-8 bytes with LF newlines and comments removed;
- transformed node kinds, UTF-8 byte ranges, node flags, original-node membership, and emit-context
  original links for every node in preorder.

The 38 byte cases cover runtime named/default/namespace/side-effect imports, runtime values and
re-exports, import attributes, string export names, UTF-8 module specifiers, TSX, module marker
retention through empty `export {}`, `verbatimModuleSyntax`, type-only imports/exports, inline type
specifiers, `import =`, `export =`, `export * as namespace` under ESNext, `import.meta`, dynamic
imports, isolated modules, and global scripts.

The verifier also checks explicit `NotSupportedException` gaps for relative import extension
rewriting, external helper imports, CommonJS-family output, ES2015 namespace export lowering,
Preserve `export =` lowering, and Node16/Preserve `import =` require-helper generation. Value-import
elision, use-strict prologue injection, runtime enum/namespace syntax, decorators, JSX lowering,
and CommonJS-family transforms are outside this slice.

The offline Go oracle uses `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`, and deletes its
temporary module after the run.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/transformbase/TransformBaseVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/transformbase/bin/Release/net11.0/TransformBaseVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal
```
