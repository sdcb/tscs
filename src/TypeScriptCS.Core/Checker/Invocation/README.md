# Checker invocation slice

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This slice connects parsed ordinary `CallExpression` nodes to the shared checker
state. It checks the callee through `Checker/Expressions`, resolves call
signatures through `Checker/Calls`, caches the result in `SignatureLinks`, and
returns the resolved signature's type through `Checker/Symbols`.

Common non-generic call diagnostics are reported from the same relation and
arity checks used during overload resolution: TS2345 argument mismatches,
TS2554 fixed-arity errors, TS2555 rest-arity errors, overload failure chains,
and related missing-argument information. Generic inference, explicit type
arguments, spread arguments, optional calls, and complete non-callable-target
diagnostics remain explicit unsupported boundaries.

Untyped and error call targets follow the upstream `resolveUntypedCall` and
`resolveErrorCall` paths: arguments are checked in order, unresolved identifiers
retain their real TS2304 diagnostics, and repeated calls reuse the shared any or
unknown signature identity.
