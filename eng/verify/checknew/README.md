# Checker new-expression verification

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). This verifier references the real
`TypeScriptCS.Core` project and exercises
`src/TypeScriptCS.Core/Checker/NewExpressions` through parsed, bound, and
checked `NewExpression` nodes. The C# snapshots enter through the production
`Checker.CheckExpression` dispatch and also verify the deferred source-check
entry for failed new expressions.

The Go oracle runs the pinned upstream compiler through temporary read-only
overlay hooks in `.reference/TypeScript/tsc/internal`. Both sides load a real
program from `tsconfig.json`, check a selected new expression twice, resolve and
read back its cached signature, populate the candidate list, and compare the
result type, signature fields, return-type identity, UTF-8 byte ranges, and full
diagnostic chains.

Cases cover:

- valid constructor calls with primitive, literal, union, `any`, and `unknown`
  return and parameter types;
- required, optional, and fixed-tuple rest arguments;
- TS2345 argument mismatches, TS2554/TS6210 arity failures, and constructor
  overload selection/failure chains;
- parenthesized and property-access callee targets;
- `new C` without an argument list, `any` targets, and unresolved identifiers;
- abstract constructor types, nullable targets, and non-constructable primitive,
  object, union, and property-access targets;
- call-signature targets under strict and non-strict `NoImplicitAny`, covering
  TS2350, TS2679, and TS7009;
- constructing a locally declared class through its real constructor signature;
- contextually typed function arguments checked through real signature comparison;
- generic wrapper constructors with explicit and inferred type arguments,
  including mismatched positional arguments;
- generic construct and call candidates with explicit or inferred type
  arguments, defaults, constraints, type-argument arity errors, contextual
  return inference, and generic overload selection/failure;
- untyped targets with explicit type arguments under TS2347;
- UTF-8 diagnostic offsets with non-ASCII identifiers and arguments.

Explicit boundary checks confirm unsupported spread arguments, non-array rest
applicability, and mixed union signature merging fail explicitly.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checknew -UpstreamRoot .reference/TypeScript/tsc/internal
```

The Go oracle runs offline with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and
`GOPROXY=off`. Temporary fixtures and overlay hooks are created under the system
temporary directory and removed after the run; no upstream file is modified.
