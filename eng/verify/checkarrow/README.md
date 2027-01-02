<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: documents the offline CheckArrowVerifier harness.
-->

# CheckArrowVerifier

This offline differential verifier exercises
`src/TypeScriptCS.Core/Checker/FunctionExpressions` against the pinned Go
checker. Its unique assembly name is `CheckArrowVerifier`; the matching
`InternalsVisibleTo` lives in the FunctionExpressions module itself.

The harness parses and binds real TypeScript source files, then covers:

- context-sensitive arrows, contextual parameter assignment, optional and
  defaulted parameters, and non-contextual explicit annotations;
- non-union, union, mismatched-union, multiple-call, and explicitly pushed
  contextual signatures;
- literal preservation versus widening, nested contextual returns, and
  return-expression contextual types;
- block return aggregation, void/undefined fallbacks, strict-null unioning,
  function-expression blocks, and identifier returns;
- deferred annotated-arrow return checks, including diagnostic code and span;
- real mainline `CheckExpression` dispatch for annotated arrows, annotated
  function expressions, contextual initializers, callback parameters, and
  return-type diagnostics;
- mainline `CheckExpressionWithContextualType` callback typing for both arrows
  and function expressions, including inferred callback return types;
- a strict positive mainline callback-call fixture that compares Go and C#
  call resolution, void result, resolved `take` signature, contextual callback
  type and signature, and the exact upstream `2454@47..51` take-before-assignment
  diagnostic for the preserved `take(x => "ok")` sample, together with
  resolved-signature identity, callback parameter/return identities, and exact
  diagnostic code and UTF-8 span in the C# positive check;
- generic arrows and function expressions with explicit or inferred returns,
  multiple type parameters, constraints, defaults, defaults and constraints
  referencing earlier type parameters, generic contextual typing, generic union
  signature comparison and mismatch, and higher-order function types that
  reference outer type parameters;
- generic diagnostics with code and UTF-8 byte spans for unsatisfied defaults,
  required parameters after optional parameters, duplicate type parameters,
  forward default references, self defaults, reserved type-parameter names, and
  circular constraints;
- a realistic multi-line generic helper corpus with a UTF-8 comment, checking
  every generic arrow and function expression in source order with exact
  node-range, type, and signature summaries;
- cache and identity behavior for repeated signatures, result types,
  parameter types, and inferred return types;
- six explicit unsupported boundaries (unannotated non-contextual parameters,
  call-argument contexts, named collision checks, async returns, generator
  returns, and object-literal methods).

The oracle is `oracle_hook.go`. It is compiled only through a temporary Go
overlay in the system temporary directory; it never writes into the upstream
checkout. Its minimal checker fixture initializes the same closure fields as
upstream `initializeClosures`, so generic constraint and default instantiation
runs through the real Go checker code. The runner uses the cached offline Go
`1.27.4` toolchain with `GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`.
`TSCS_GO1274` can point at an explicit toolchain binary; otherwise the verifier
locates the cached module toolchain under `GOMODCACHE`/`GOPATH`.

Run through the unified verifier from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkarrow -UpstreamRoot .reference/TypeScript/tsc/internal
```

Or build and run the project directly:

```powershell
dotnet build eng/verify/checkarrow/CheckArrowVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/checkarrow/bin/Release/net11.0/CheckArrowVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

A successful run reports 158 legacy, 44 mainline, 9 callback-call, and 165
generic differential observations, 6 explicit slice gap checks, 6 callback-call
positive checks, 2 identity/cache checks, and 21 generic identity/diagnostic
checks. The temporary
Go module and overlay are removed on both success and failure. Build outputs
remain ignored by the repository and are not staged.

The verifier intentionally rejects unsupported branches instead of treating a
missing implementation as success. Current gaps are listed in
`src/TypeScriptCS.Core/Checker/FunctionExpressions/README.md`.
