<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
  Apache-2.0 modifications: documents the ESNext module syntax slice and unresolved dependencies.
-->
# Module syntax transformer

This directory ports the ESNext path of `internal/transformers/moduletransforms/esmodule.go`
and composes it with the existing `TypeEraserTransformer` in the same order as the Go emitter:
type erasure runs first, followed by the ES module syntax transform.

The slice preserves runtime ES imports and exports, removes type-only declarations through the
existing type eraser, elides `import =` and `export =` for ESNext, clears modifiers and type-only
flags when updating runtime re-exports, and appends `export {}` when erasure removed the last
top-level external-module indicator from an external module. It reuses the generated node factory,
update identity rules, byte ranges, and original-node tracking.

The following branches depend on modules that are not yet present in Core and fail explicitly when
selected:

- `rewriteRelativeImportExtensions`: content-mapper, output-path, and helper expression support;
- `importHelpers`: emit-helper registration and standard/custom prologue splitting;
- Node16/Preserve `import =` require-helper generation and `export =` assignment rewriting;
- ES2015 `export * as namespace` generated-name lowering.

Value-import usage analysis (`ImportElisionTransformer`), use-strict prologue injection,
enum/namespace runtime syntax, decorators, JSX lowering, and CommonJS/AMD/UMD/System module
transforms are outside this slice. The verifier therefore compares against the real upstream
`TypeEraserTransformer` followed by `ESModuleTransformer`, uses runtime imports that remain under
Go's normal pipeline, and enables `verbatimModuleSyntax` when testing inline type-only bindings.
