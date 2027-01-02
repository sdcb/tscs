<!--
  Source: microsoft/TypeScript v7.1.2
  (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
  .reference/TypeScript/tsc/internal/compiler/{emitter.go,emitHost.go,program.go}.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: documents the guarded in-memory JavaScript emit
  slice, its verified boundary, and the upstream stages that remain missing.
-->

# Guarded in-memory JavaScript emit slice

This directory ports the JavaScript emit driver from upstream
`internal/compiler/emitter.go` and the emit-entry part of `program.go`. It is a
deliberately narrow slice: it closes the path from parsed TypeScript source to
JavaScript text in memory using the repository's real `Parser`,
`TypeEraserTransformer`, checker-backed `RuntimeEmitStage`, `JSXTransformer`,
merged ESNext `ESModuleTransformer`, `Printer`, `TextWriter`, and AST node
factory.

It is not a complete transpiler. The upstream transformer chain also includes
checker-backed import elision, full checker resolution, decorator transforms,
preserved/React Native JSX modes, ES downleveling, non-ESNext module emit, and
const-enum inlining. Those stages remain outside this slice. `SupportedSubset`
and `RuntimeEmitSupport` therefore reject every input or option whose emitted
bytes would depend on them instead of printing TypeScript syntax as if it were
JavaScript.

## Execution order

`EmitterDriver.Emit` mirrors the supported part of upstream `Program.Emit`:

1. Return `null` immediately for an already-cancelled token.
2. Apply the supported `HandleNoEmitOptions` behavior.
3. Validate options and filter targets with `SourceFileMayBeEmitted`,
   `getSourceFilesToEmit`, and the JavaScript output path rules from
   `internal/outputpaths`.
4. Preflight every file that will enter transformation, so unsupported syntax
   fails before any output is written.
5. Queue emitters in source-file order. Upstream's
   `singleThreadedWorkGroup` pops from the end, so transform/print writes run in
   reverse source order, while `CombineEmitResults` preserves source order in
   `EmitResult.EmittedFiles`.
6. For each emitter, create one `EmitContext`, run the real
   `TypeEraserTransformer`, the checker-independent empty-module elision subset,
   then the checker-backed `RuntimeEmitStage` when `verbatimModuleSyntax`
   requires runtime lowering, and then the real
   `Transformer.Jsx.JSXTransformer` when JSX emission is enabled for a
   JSX-language source file. `InMemoryEmitHost.GetCheckerEnumResolver` lazily
   builds a `Checker.Program` over the exact parsed source-file nodes through
   `RuntimeEmitChecker`, so enum values and export containers use the real
   checker and `CheckerEnumResolver`. Apply the upstream
   `UseStrictTransformer` prologue rule and run the merged
   `Transformer.ModuleSyntax.ESModuleTransformer` in the same context. Calling
   these stages directly preserves upstream transformer order, where runtime
   syntax runs before JSX, JSX runs before `UseStrict`, and `UseStrict`
   precedes the module transformer. Verify that no TypeScript-only node,
   modifier, type-only import/export marker, or residual JSX node survived,
   and print with the real `Printer` into a `TextWriter`.
7. When `SourceMap` or `InlineSourceMap` is enabled, create the real
   `SourceMap.Generator` with the JS base name, normalized `sourceRoot`, and
   upstream map directory selection, then let `Printer.Write` emit mappings.
   Snapshot `SourceMapEmitResult`, append the `//# sourceMappingURL=` comment,
   compute `WriteFileData.SourceMapUrlPos`, write the external `.map` file
   before the JS file, and serialize maps with the Go `json/v2` field order and
   RFC 8785 minimal escaping. Without a generator, append the printer newline.
8. Optionally add the UTF-8 BOM after capturing the writer byte position, invoke
   the write callback or `EmitHost.WriteFile`, and record write failures as
   diagnostic 5033, matching `Could_not_write_file_0_Colon_1`.

`UseStrictTransformer` reproduces
`internal/transformers/estransforms/usestrict.go` and `EnsureUseStrict` from
`internal/printer/factory.go` because target `ESNext` skips the downlevel
transformers but still runs the strict-prologue stage. External ES modules do
not receive a `"use strict"` prologue, matching upstream `UseStrict`.

## Supported boundary

- Input is a non-declaration `.ts`, `.mts`, or `.tsx` source file with
  `ScriptKind.TS` or `ScriptKind.TSX`; `.tsx` is accepted only with an enabled
  JSX transform mode.
- Both global scripts and real ESNext modules are supported. External modules,
  `import.meta`, dynamic `import()`, forced module detection, and `.mts` module
  output to `.mjs` are accepted when the emitted format is ES2015 or newer.
- Effective target and module kind are `ESNext`, and the host-selected file
  format must be ES2015 or newer. Downleveling and CommonJS-family module
  transforms are rejected.
- TypeScript syntax supported by the real type eraser is accepted: type
  declarations, annotations, generics, `as`/`satisfies`/non-null assertions,
  accessibility modifiers, overloads, `this` parameters, `implements`, ambient
  declarations, and related erasable forms covered by the existing differential
  transformer verifier.
- Runtime JavaScript syntax at `ESNext` is preserved, including classes,
  async/await, optional chaining, nullish coalescing, template literals,
  destructuring, Unicode identifiers, and comments.
- Classic JSX (`JsxEmit.React`) lowers through `React.createElement`/
  `React.Fragment`, `jsxFactory`, `jsxFragmentFactory`, qualified entity names,
  `ReactNamespace`, and `@jsx`/`@jsxFrag` pragmas. Children, entities, fragments,
  boolean/string/expression attributes, hyphenated and namespaced attributes,
  nested elements, spreads, and class-like entity factories are handled by the
  real `JSXTransformer`.
- Automatic JSX (`JsxEmit.ReactJSX`) emits sorted `jsx`/`jsxs`/`Fragment`
  runtime imports from `jsxImportSource` (default `react`) and supports
  key-after-spread `createElement` fallback. Development JSX
  (`JsxEmit.ReactJSXDev`) emits `jsxDEV`, `_jsxFileName`, `source` line/column
  metadata, `self`, and static-child flags. `@jsxRuntime`,
  `@jsxImportSource`, `@jsx`, and `@jsxFrag` pragmas override options in the
  upstream order.
- `JsxEmitResolver` supplies only checker-independent factory/fragment and
  pragma selection for the guarded subset. Namespace/module containers that
  would require checker export-container qualification are rejected before
  transform; generated runtime imports are inserted after ImportElision, so no
  checker import-link table is required.
- With `verbatimModuleSyntax`, upstream skips checker-backed import elision and
  const-enum inlining. Runtime default, named, namespace, side-effect, and
  re-export forms are preserved without checker results. Inline `type`
  specifiers are erased by the real type eraser; `import {} from`,
  `export {}`, and `export {} from` remain in source order. `import =` and
  `export =` are elided by the ESNext module stage.
- With `verbatimModuleSyntax`, enum and preserved const-enum declarations,
  instantiated namespaces, constructor parameter properties, and internal
  `import =` aliases lower through `RuntimeEmitStage` and the real
  `CheckerEnumResolver`. Ambient and type-only declarations are elided by the
  type eraser. `RuntimeEmitSupport` rejects shapes outside the ported runtime
  transformer before output, including exported namespace destructuring.
- Without `verbatimModuleSyntax`, module syntax is accepted only where Go
  ImportElision is provably checker-independent on this slice: side-effect
  imports, fully type-only imports or import specifiers, fully type-only export
  declarations or specifiers, `export *`, `export * as ns`, declarations with
  `export`/`export default` modifiers, `import.meta`, and dynamic imports.
  Type-only imports and exports which remove the last module indicator cause
  the module stage to append the same synthetic `export {};` as upstream.
  Source-written empty named imports/exports are removed by the checker-independent
  `EmptyNamedModuleElisionTransformer`; empty export declarations are then
  restored at the end with the same synthetic `export {};` when needed.
- Checker-dependent value bindings are rejected unless `verbatimModuleSyntax`
  is enabled: default/namespace/value named imports, value export specifiers,
  `export default <expression>`, `export =`, and value `import =`.
- Supported emit controls are `All`, `OnlyJs`, `TargetSourceFiles`,
  `ForceEmit`, `WriteFile`, `NoEmit`, `NoEmitForJsFiles`, `OutDir`, `RootDir`,
  `RemoveComments`, `NewLine`, `EmitBOM`, `NoEmitHelpers`, `VerbatimModuleSyntax`,
  `IsolatedModules`, forced module detection, `SourceMap`, `InlineSourceMap`,
  `InlineSources`, `SourceRoot`, `MapRoot`, `Jsx`, `JsxFactory`,
  `JsxFragmentFactory`, `JsxImportSource`, and `ReactNamespace`.
- Source maps preserve Go field order, source paths, UTF-16 generated/source
  columns, UTF-8 source positions, relative map directories, absolute or
  relative `mapRoot` URLs, `sourceRoot` normalization, inline base64 data URLs,
  optional `sourcesContent`, CRLF, BOM placement, and map-before-JS write order.
  `InlineSourceMap` takes URL precedence over `SourceMap`; `InlineSources`
  without a map mode remains a normal JS emit. Map and JS write failures retain
  already-written files and report diagnostic 5033 in upstream order.
- The in-memory host suppresses declaration files, external-library files,
  referenced-project files, and blocked output paths, and retains outputs in
  write order as well as by normalized path.

## Explicitly unsupported

The following options or constructs throw `EmitUnsupportedException`:

- enums, namespaces/modules, and parameter properties without
  `verbatimModuleSyntax`; unsupported runtime shapes such as exported
  namespace destructuring; and auto-accessor fields;
- decorators, `using` declarations, namespace export declarations, and CommonJS
  module indicators;
- `JsxEmit.Preserve`, `JsxEmit.ReactNative`, TSX without a `react`,
  `react-jsx`, or `react-jsxdev` transform mode, and JSX factory qualification
  requiring checker namespace containers;
- checker-dependent import elision forms without `verbatimModuleSyntax`, as
  listed above;
- `ScriptKind.JS`, `ScriptKind.JSX`, `ScriptKind.JSON`, declaration files,
  and `.cts`;
- targets other than `ESNext`, module kinds other than `ESNext`, non-ES module
  file formats, `OutFile`, and import helpers;
- declaration emit and declaration maps;
- relative import extension rewriting, incremental builds, build mode, and
  `NoEmitOnError` diagnostics;
- content-mapped files, and declaration-only or builder-signature emit modes.

The missing upstream stages are checker-backed `ImportElision`, legacy and
standard decorator transforms, all ES downlevel transforms,
CommonJS/AMD/UMD/System/Node/Preserve module transforms, const-enum inlining,
full checker/emit-resolver integration beyond the runtime enum resolver,
exported namespace destructuring flattening, declaration transformers,
declaration source-map generation, content mappers, project-reference
redirection, build-info emit, tracing, and the parallel checker/emit scheduler.
