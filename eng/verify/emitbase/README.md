<!--
  Source: microsoft/TypeScript v7.1.2
  (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
  .reference/TypeScript/tsc/internal/compiler/{program.go,emitter.go}.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: documents the Go Program.Emit byte-level verifier
  for the guarded ESNext module and type-erasure emitter slice.
-->

# Emitbase verifier

`EmitbaseVerifier` compiles the real `TypeScriptCS.Core` project and compares
the guarded in-memory emitter against the real upstream Go
`compiler.NewProgram(...).Emit(...)` output. The oracle uses virtual files,
`NoLib`, `SkipModuleResolution`, and a memory `WriteFile` callback. It compares
callback write order, `EmitResult.EmittedFiles` order, skip state, diagnostic
codes, output paths, and exact UTF-8 bytes.

The differential suite covers scripts and ESNext modules, verbatim preserved
imports/re-exports, inline and declaration-only type imports/exports, synthetic
empty exports, source-written empty imports/exports, `import.meta`, dynamic
`import()`, import/export attributes, UTF-8 module specifiers, comments, CRLF
and LF newlines, BOM, `OutDir`/`RootDir`, multiple files, `NoEmit`, `ForceEmit`,
`NoEmitForJsFiles`, `.mts` to `.mjs`, forced module detection, isolated modules,
and write-error diagnostic 5033.

Source-map verification compares both written JS and `.map` bytes as well as
`EmitResult.SourceMaps` (`InputSourceFileNames`, `GeneratedFile`, raw map
fields, mappings, and `sourcesContent`) and each callback's
`SourceMapUrlPos`, source-file identity, and diagnostics. Cases cover external
maps, multi-file module maps, relative/absolute `sourceRoot` and `mapRoot`,
inline base64 maps, inline sources, Unicode paths/content, CRLF+BOM offsets,
empty files, `NoEmit`, inline-map precedence, and map/JS write failures.

TSX verification covers classic `react`, automatic `react-jsx`, and development
`react-jsxdev` across scripts and ESNext modules. Cases exercise factory and
fragment options, qualified entities, `ReactNamespace`, `@jsx`/`@jsxFrag`,
`@jsxRuntime`/`@jsxImportSource`, entities and whitespace, spread/key fallback,
generated-name collisions, dev filename/source locations, multiple `.tsx`
modules, and external/inline source maps with TSX input mappings. Unsupported
`preserve`, `react-native`, non-ESNext target, and TSX-without-JSX options fail
explicitly.

The checker boundary is verified explicitly. Without `verbatimModuleSyntax`,
value-bearing imports, value re-exports, export assignments, export-equals, and
value import-equals fail with `EmitUnsupportedException` because upstream
ImportElision would require checker reference data. With
`verbatimModuleSyntax`, those runtime module forms are preserved or elided by
the real ESNext module transformer without checker decisions. Local checks also
cover callback order, source identity, host storage, blocked outputs,
cancellation, filtering, atomic preflight, and unsupported-feature messages.

With `verbatimModuleSyntax`, differential cases also cover checker-backed
runtime lowering for enums, preserved const enums, instantiated namespaces,
constructor parameter properties, combined runtime-before-JSX TSX emission,
external source maps with inline sources, and Unicode inline source maps. Each
case is compared byte for byte with the real Go emitter; non-verbatim runtime
syntax remains on the explicit unsupported boundary, and exported namespace
destructuring is rejected with its concrete porting gap.

From the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name emitbase `
  -UpstreamRoot .reference/TypeScript/tsc/internal
```

The manifest uses `AssemblyName` `EmitbaseVerifier`, whose directory-specific
identity matches the `InternalsVisibleTo` grant in the `Compiler/Emit` slice.
