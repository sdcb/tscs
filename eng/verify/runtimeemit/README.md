<!--
  Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
  .reference/TypeScript/tsc/internal/compiler/{program.go,emitter.go} and
  .reference/TypeScript/tsc/internal/transformers/tstransforms/runtimesyntax.go.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: documents the standalone runtime-emit byte verifier.
-->

# Runtime emit verifier

`RuntimeEmitVerifier` is the dedicated offline differential suite for
`TypeScriptCS.Compiler.RuntimeEmit`. It builds each source as a real single-file
`ProgramGraph -> Program -> Checker`, binds through the production binder, and
uses `CheckerEnumResolver` with the ported `EnumRuntimeSyntaxTransformer`.
Local output runs the same ESNext, `verbatimModuleSyntax`, LF, no-BOM pipeline
positions as upstream: type erasure, runtime syntax, use-strict, ESNext module
syntax, and the production printer.

Each result is compared byte for byte with a pinned Go `Program.Emit` running
the same options and in-memory source. The suite also verifies support
decisions, including explicit rejection of exported namespace destructuring
and unsupported compiler-option combinations.

The built-in cases cover numeric and string enums, checker-evaluated member
values, cross-enum references, nested and exported namespaces, elided type-only
and ambient namespaces, parameter properties (including a derived constructor
with statements before `super`), preserved const enums, internal import
aliases, and Unicode comments. When corpus roots are supplied, the verifier
also checks all 43 Vue/Hono files that previously blocked on enum, namespace,
or parameter-property syntax.

Run from the repository root:

```powershell
pwsh ./eng/verify/run.ps1 runtimeemit -Upstream .reference/TypeScript/tsc/internal
```

To include the locked corpus files, supply the Vue and Hono corpus roots:

```powershell
dotnet ./eng/verify/runtimeemit/bin/Release/net11.0/RuntimeEmitVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --vue-root '<vue-root>' `
  --hono-root '<hono-root>'
```
