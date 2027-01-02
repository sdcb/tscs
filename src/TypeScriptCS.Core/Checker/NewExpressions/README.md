# Checker new-expression slice

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The upstream reference is
`.reference/TypeScript/tsc/internal/checker/checker.go`.

Upstream v7.1.2 has no standalone `checkNewExpression`: `checkCallExpression`
contains the `KindNewExpression` branch and delegates signature resolution to
`getResolvedSignature`, `resolveSignature`, and `resolveNewExpression`. This
slice mirrors those branches in this order:

- `CheckNewExpression` is the production entry for parsed `NewExpression`
  nodes. It performs type-argument grammar checking, resolves and caches the
  signature, rejects call-signature declarations under `new` with TS7009 when
  `NoImplicitAny` is enabled, and returns the resolved return type with the
  same object identity as the signature return type.
- `GetResolvedNewExpressionSignature` ports the `getResolvedSignature` cache
  contract over the shared `SignatureLinks`, including repeated calls and
  candidate-output reruns.
- `ResolveNewExpression` ports `resolveNewExpression` in source order: non-null
  target checking, apparent type, any/error target handling, construct
  signatures, constructor accessibility, abstract checks, call-signature
  fallback with TS2350/TS2679, and the non-constructable target diagnostic chain.
  Direct class targets prepare property-flavored constructor signatures before
  checking, matching the upstream signature shape for parameter properties.
- `ResolveNewCall`, `ChooseOverloadForNew`, `HasCorrectArityForNew`, and
  `IsNewSignatureApplicable` apply the NewExpression branches of the shared
  calls logic. Generic candidates follow upstream `chooseOverload`: explicit
  type arguments are checked through the Invocation slice, inferred arguments
  use the shared Inference context and contextual-expression helpers, the
  Signature slice instantiates the candidate, and contextual arguments are
  re-inferred with the second applicability pass. Overload failure selects the
  longest instantiated signature through the NewExpression fallback path and
  keeps the candidate-output list synchronized with instantiated identities.
  The NewExpression-specific wrappers exist because the current shared
  ordinary-call entry points reject non-`CallExpression` nodes.

The supported domain covers non-generic and generic constructor and call
candidates, including explicit and inferred type arguments, constraints and
defaults, primitive, literal, union, `any`, and `unknown` parameters; required,
optional, and fixed-tuple rest parameters; construct-signature overloads and
overload failure chains; `new C` without parentheses; parenthesized and
property-access targets; nullable targets; `any` and unresolved targets;
abstract constructor types; and call-signature targets under strict and
non-strict `NoImplicitAny`.

Explicit boundaries throw `NotSupportedException` instead of fabricating a
result. These include class-declaration type construction and unresolved class
base types owned by later checker slices, spread arguments, non-array rest
applicability, mixed union signature merging, JS require/await hints,
import-origin recovery, and deprecated-call suggestions.

`Checker/Expressions` routes `Kind.NewExpression` to the production entry in
the same worker position and with the same check mode as Go:

```csharp
case Kind.NewExpression:
    return CheckNewExpression(node, checkMode);
```

`Checker/SourceChecking` also handles deferred `NewExpression` nodes through
`ResolveUntypedNewCall`, matching the upstream deferred-node path after overload
resolution fails and queues a new expression for argument rechecking.
