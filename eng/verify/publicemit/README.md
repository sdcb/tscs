<!--
  Source: microsoft/TypeScript v7.1.2
  (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
  .reference/TypeScript/tsc/internal/compiler/program.go.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: documents the independent public emitter verifier.
-->

# Public emitter verifier

`PublicEmitVerifier` exercises only the public `TypeScriptCS.Public.Emit` API.
It runs the read-only Go upstream compiler through an offline temporary module
and treats real `Program.Emit` output as the oracle.

The verifier checks:

- UTF-8 output bytes for valid ESNext single-file inputs, including type
  erasure, Unicode text, modern runtime syntax, CRLF/LF, comment removal, BOM
  emission, prologue handling, empty/type-only files, a semantic type error
  that must not block emit, and driver-supported ESNext modules.
- ESNext module output for exported declarations, side-effect imports,
  type-only imports/exports, synthetic empty exports, star re-exports,
  `import.meta`, dynamic `import()`, forced-module `.mts` files, and
  `VerbatimModuleSyntax` preservation of runtime import/export bindings.
- `VerbatimModuleSyntax` runtime lowering for enums (including preserved
  const enums), namespaces with exported values, and constructor parameter
  properties, each compared byte for byte with real Go `Program.Emit`.
- The parse-error boundary against `Program.Emit` with `NoEmitOnError`: both
  paths skip output and report identical diagnostic code, category, message,
  and half-open UTF-8 byte range. A companion default-options oracle call
  confirms upstream normally continues after parse errors while the public
  facade deliberately fails.
- Explicit `NotSupportedException` failures for checker-dependent value
  imports/re-exports without `VerbatimModuleSyntax`, non-verbatim enums,
  namespaces, and parameter properties, decorators, `using`, auto-accessors,
  declaration files, and non-`.ts`/`.mts` extensions.
- Argument contracts and the no-disk-write guarantee of the in-memory facade.
