<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: documents the offline CheckReturnVerifier harness.
-->

# CheckReturnVerifier

This offline differential verifier exercises
`src/TypeScriptCS.Core/Checker/ReturnInference` against the pinned Go checker.
Its unique assembly name is `CheckReturnVerifier`; the matching
`InternalsVisibleTo` grant lives in the ReturnInference module itself.

The harness parses and binds real TypeScript sources, initializes the real
checker primitives and script globals, and invokes
`GetReturnTypeFromBodyForFunctions` directly. The same entry is now used by the
production Functions path; `eng/verify/checkfunc` verifies the integrated
Program and signature behavior against Go, including its SourceChecking path.

Coverage includes:

- missing bodies and expression-bodied arrows/functions;
- single returns, multiple returns in source order, duplicate returns, and
  unreachable returns that upstream still aggregates;
- simple `if`/`else`, nested branches, `switch`, `try`/`catch`, `while`, `do`,
  and `for` return traversal;
- empty bodies, bare returns, branch-plus-bare returns, and throw-only bodies;
- strict-null `undefined` augmentation versus loose-null behavior;
- literal, primitive, boolean, union, conditional-expression, and normal
  function/arrow-body widening;
- UTF-8 internal byte offsets through a non-ASCII string return;
- contextual literal preservation, contextual primitive widening, and
  contextual `undefined` versus `void`;
- ordinary helper calls with annotated number, union, literal, and `never`
  returns;
- bare recursive calls in declarations, arrows, named function expressions,
  mixed return sets, and recursive-plus-bare-return bodies;
- check-mode bit stripping, result identity, return-expression caching, and
  non-normal cache avoidance.

The C# fixtures are serialized as JSON into the Go process environment, so the
oracle and harness share a single fixture source list. `oracle_hook.go` is
compiled only through a temporary Go module and overlay in the system temp
directory; it never writes into the upstream checkout. The process runs the
cached offline Go `1.27.4` toolchain with `GOWORK=off`, `GOPROXY=off`, and
`GOSUMDB=off`. `TSCS_GO1274` can override the executable location.

Run through the unified verifier from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkreturn -UpstreamRoot .reference/TypeScript/tsc/internal
```

Or build and run the project directly:

```powershell
dotnet build eng/verify/checkreturn/CheckReturnVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/checkreturn/bin/Release/net11.0/CheckReturnVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

A successful run compares 165 strict Go observations across 40 fixtures and
passes two explicit gap checks (async and generator inference) plus three
identity/cache checks.

Remaining gaps are recorded in
`src/TypeScriptCS.Core/Checker/ReturnInference/README.md`: async/generator,
promise/await/yield inference, structured subtype union reduction through the
relation slice, and reassigned mutable self-initialized variables.
