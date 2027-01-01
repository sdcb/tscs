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
  emission, prologue handling, empty/type-only files, and a semantic type error
  that must not block emit.
- The parse-error boundary against `Program.Emit` with `NoEmitOnError`: both
  paths skip output and report identical diagnostic code, category, message,
  and half-open UTF-8 byte range. A companion default-options oracle call
  confirms upstream normally continues after parse errors while the public
  facade deliberately fails.
- Explicit `NotSupportedException` failures for module syntax, enums,
  namespaces, parameter properties, decorators, `using`, auto-accessors,
  `import.meta`, declaration files, and non-`.ts` extensions.
- Argument contracts and the no-disk-write guarantee of the in-memory facade.
