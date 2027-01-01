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
`TypeEraserTransformer`, `Printer`, `TextWriter`, and AST node factory.

It is not a complete transpiler. The upstream transformer chain includes import
elision, runtime syntax lowering, decorators, JSX, downleveling, module emit,
const-enum inlining, and checker-backed resolution. Those stages are absent.
`SupportedSubset` therefore rejects every input or option that would require
them instead of printing TypeScript syntax as if it were JavaScript.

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
   `TypeEraserTransformer`, verify that no TypeScript-only node or modifier
   survived, apply the upstream `UseStrictTransformer` prologue rule in the
   same context, and print with the real `Printer` into a `TextWriter`.
7. Append the upstream printer newline, optionally add the UTF-8 BOM, invoke
   the write callback or `EmitHost.WriteFile`, and record write failures as
   diagnostic 5033, matching `Could_not_write_file_0_Colon_1`.

`UseStrictTransformer` reproduces
`internal/transformers/estransforms/usestrict.go` and `EnsureUseStrict` from
`internal/printer/factory.go` because target `ESNext` skips the downlevel
transformers but still runs the strict-prologue stage.

## Supported boundary

- Input is a non-declaration `.ts` file with `ScriptKind.TS`.
- The file is a script, not an external or CommonJS module. Import, export,
  `import.meta`, and module-detection forcing are rejected.
- Effective target and module kind are `ESNext`. Downleveling and non-ESNext
  module transforms are rejected.
- TypeScript syntax supported by the real type eraser is accepted: type
  declarations, annotations, generics, `as`/`satisfies`/non-null assertions,
  accessibility modifiers, overloads, `this` parameters, `implements`, ambient
  declarations, and related erasable forms covered by the existing differential
  transformer verifier.
- Runtime JavaScript syntax at `ESNext` is preserved, including classes,
  async/await, optional chaining, nullish coalescing, template literals,
  destructuring, Unicode identifiers, and comments.
- Supported emit controls are `All`, `OnlyJs`, `TargetSourceFiles`,
  `ForceEmit`, `WriteFile`, `NoEmit`, `NoEmitForJsFiles`, `OutDir`, `RootDir`,
  `RemoveComments`, `NewLine`, `EmitBOM`, and `NoEmitHelpers`.
- The in-memory host suppresses declaration files, external-library files,
  referenced-project files, and blocked output paths, and retains outputs in
  write order as well as by normalized path.

## Explicitly unsupported

The following options or constructs throw `EmitUnsupportedException`:

- enums and enum members, namespaces/modules, parameter properties, and
  auto-accessor fields;
- decorators, JSX, `using` declarations, and `import.meta`;
- import/export declarations and all module sources or forced module detection;
- `ScriptKind.JS`, `JSX`, `TSX`, `JSON`, declaration files, `.mts`, and `.cts`;
- targets other than `ESNext`, module kinds other than `ESNext`, `OutFile`,
  isolated modules, verbatim module syntax, and import helpers;
- declaration emit, declaration maps, source maps, inline source maps, and
  inline sources;
- relative import extension rewriting, incremental builds, build mode, and
  `NoEmitOnError` diagnostics;
- content-mapped files, and declaration-only or builder-signature emit modes.

The missing upstream stages are import elision, runtime syntax lowering,
legacy and standard decorator transforms, JSX transforms, all ES downlevel
transforms, CommonJS/AMD/UMD/System/Node/Preserve module transforms, const-enum
inlining, checker/emit-resolver integration, declaration transformers, source
map generation, content mappers, project-reference redirection, build-info
emit, tracing, and the parallel checker/emit scheduler.
