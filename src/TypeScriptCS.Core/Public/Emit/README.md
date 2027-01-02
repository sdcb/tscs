<!--
  Source: microsoft/TypeScript v7.1.2
  (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
  .reference/TypeScript/tsc/internal/compiler/{program.go,emitter.go} and
  .reference/TypeScript/tsc/internal/parser/parser.go.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: documents the public single-file in-memory ESNext emitter facade.
-->

# Public in-memory emitter

`SourceEmitter.EmitSourceFile` is a small public facade over the migrated
`Compiler.Emit.EmitterDriver`. It parses one rooted, normalized `.ts` or `.mts`
TypeScript file and returns JavaScript text in memory for the fixed `ESNext`
target and `ESNext` module kind.

The public surface is intentionally narrow:

- `SourceEmitter.EmitSourceFile(sourceText, fileName, options)` performs one
  atomic in-memory emit.
- `SourceEmitOptions` exposes LF/CRLF selection, comment removal, the UTF-8
  byte-order mark, and `VerbatimModuleSyntax` for runtime import/export
  preservation without checker-backed import elision.
- `SourceEmitResult` contains either complete JavaScript text or immutable
  diagnostics, never partial output.
- `SourceEmitDiagnostic` exposes code, category, formatted English message, and
  half-open UTF-8 byte offsets into the original source text.

The facade does not type-check, read or write files, launch processes, or
invoke the command-line compiler. JavaScript syntax is emitted only through the
existing guarded `EmitterDriver` path. Unsupported syntax or file names throw
`NotSupportedException`; parser diagnostics return a failed result with a
`null` `JavaScript` value.

ESNext modules supported by the guarded driver are accepted. These include
exported declarations, side-effect imports, type-only imports and exports,
`export *` re-exports, `import.meta`, dynamic `import()`, and forced-module
`.mts` files. With `VerbatimModuleSyntax`, runtime default, named, namespace,
import-attribute, local export, and re-export bindings are preserved without
checker resolution while inline type-only specifiers are erased.

Without `VerbatimModuleSyntax`, checker-dependent value import/export bindings
are rejected. The guarded driver also excludes enums, namespaces, decorators,
JSX, parameter properties, `using`, auto-accessor fields, declaration files,
`.cts`/CommonJS module syntax, non-ESNext module transforms, source maps, and
downlevel transforms. It is a verified slice rather than a claim of complete
TypeScript emit support.
