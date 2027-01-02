# CheckFuncVerifier

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This verifier exercises the independent `Checker/Functions` entry through the
real Program graph and checker. It compares diagnostics, signature flags,
minimum argument counts, parameter types, return types, and cached
return-expression types against the pinned Go checker over the same temporary
projects. Cases cover valid primitive and literal returns, explicit union and
intersection annotations, parameter signatures, TS2322 mismatches, conditional
return branches, strict and non-strict bare returns, code-path diagnostics,
Generic function declarations, constraints, rest parameters, untyped-parameter
TS7006/TS7019 diagnostics, default-parameter inference, and body-inferred
return types are also compared with Go. Return-inference cases cover multiple
`if`/`switch` branches, loop returns, bare and empty bodies, partial-return
`undefined` unions, direct and mixed bare self-recursion to `never`, and the
integrated SourceChecking function path.

An array literal returned from a numeric function is compared with the real Go
Program diagnostic, including its wrapper-object message chain, rather than
remaining an unsupported boundary.

A `while` statement inside a function body and a conditional return type are
also compared with the real Go Program as positive differential cases instead
of remaining unsupported boundaries.

The original array-return sample runs as a positive Go differential case, and
a second fixture binds a minimal global `Array<T>` declaration before resolving
a declared `string[]` return annotation. That fixture verifies that
`Checker.GlobalArrayType` is initialized from Program declarations.

C#-only boundary checks verify that parse diagnostics, unsupported function
forms, unsupported parameters and type nodes, unsupported body statements and
expressions, and unsupported library-dependent paths fail explicitly and repeat
the same failure.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkfunc -UpstreamRoot ../upstream/tsc/internal
```

The verifier uses the unique assembly name `CheckFuncVerifier`; its Go oracle
is compiled only from a temporary overlay and never writes into the read-only
upstream tree.
