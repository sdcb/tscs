# Checker call resolution slice

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The only upstream reference is
`.reference/TypeScript/tsc/internal/checker/checker.go` and
`.reference/TypeScript/tsc/internal/checker/relater.go`.

This directory ports the ordinary non-generic call-resolution path over the real
`Signature`, `Relations`, and `Expressions` implementations:

- `ResolveCallExpression` enters at the upstream callee-expression boundary and
  `ResolveCallExpressionFromFunctionType` collects call signatures from a
  resolved object type through the shared structured-type signature lookup.
- `ResolveCall` records the caller-visible candidates, reorders them with
  `ReorderCandidates`, obtains effective arguments, and runs the upstream
  subtype pass followed by the assignable pass.
- `ChooseOverload`, `HasCorrectArity`, and `IsSignatureApplicable` implement
  arity filtering, explicit `this` checks, contextual argument checking, and
  relation-based applicability without introducing alternate type or signature
  models.
- `GetCandidateForOverloadFailure`, `PickLongestCandidateSignature`, and
  `CreateUnionOfSignaturesForOverloadFailure` preserve fallback selection and
  combined failure signatures through the shared `Symbols` return-type resolver
  and `ObjectTypes.CreateSymbolWithType`.
- `GetTypeAtPosition`, `TryGetTypeAtPosition`, rest helpers, and
  `GetThisTypeOfSignature` are consumed from the shared `Signatures` slice;
  receiver helpers, call-chain signature cloning, and deferred-node recording
  follow their upstream order and reference identity.

The supported domain is ordinary `CallExpression` nodes with non-generic,
non-construct candidate signatures. Supported parameter shapes include required
and optional fixed parameters, `void`, fixed tuple rest parameters, and tuple
rest parameters with a trailing rest-array element. Argument expressions are
evaluated by the real `Checker/Expressions` slice.

Unported branches throw `NotSupportedException` instead of returning `any` or
an invented result. These include generic candidates and inference, explicit
type arguments, spreads and tuple-spread expansion, untyped/error/primitive call
targets, calls without signatures, invocation and call-resolution diagnostics,
optional chains, `super`, `import`, `new`, tagged templates, decorators, JSX,
generic variadic tuple elements, non-array rest applicability, Promise
awaited-type hints, shared body return-type inference, and relation-dependent
structured subtype reduction. Starting sentinel signature allocation is lazy
because the checker initialization slice owns those counters.

The independent differential verifier lives under `eng/verify/checkcalls`:

```powershell
pwsh eng/verify/run.ps1 -Name checkcalls -UpstreamRoot .reference/TypeScript/tsc/internal
```
