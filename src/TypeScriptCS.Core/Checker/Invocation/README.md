# Checker invocation slice

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This slice connects parsed ordinary `CallExpression` nodes to the shared checker
state. It checks the callee through `Checker/Expressions`, resolves call
signatures through `Checker/Calls`, caches the result in `SignatureLinks`, and
returns the resolved signature's type through `Checker/Symbols`.

Common call diagnostics are reported from the same relation and arity checks
used during overload resolution: TS2345 argument mismatches, TS2554 fixed-arity
errors, TS2555 rest-arity errors, TS2344 constraint failures, TS2558 explicit
type-argument arity errors, overload failure chains, and related
missing-argument information.

Generic calls reuse the shared `Checker/Inference` helpers for contextual
return inference, argument inference, constraints, signature instantiation, and
overload-failure instantiation. Explicit type arguments are resolved through
the shared type-node and inference constraint paths. Generic non-array rest
inference, spread arguments, optional calls, and complete non-callable-target
diagnostics remain explicit unsupported boundaries.

Untyped and error call targets follow the upstream `resolveUntypedCall` and
`resolveErrorCall` paths: arguments are checked in order, unresolved identifiers
retain their real TS2304 diagnostics, and repeated calls reuse the shared any or
unknown signature identity.

Non-array rest parameters follow upstream `getSpreadArgumentType` semantics:
remaining non-spread arguments are contextualized and combined into the tuple
used by signature applicability, including overload selection and TS2345/TS2555
diagnostics. Spread elements themselves remain explicit unsupported boundaries.

Ordinary calls also run the upstream non-null target check before signature
resolution. This reports TS2721/TS2722/TS2723 for possibly null or undefined
callees, strips nullable constituents from function unions, and reports
TS18046/TS2571 for `unknown` targets. Identifier callee spelling suggestions
report TS2552 with the same lexical lookup and edit-distance rules as Go for the
supported branch; class-member, type-only, and JavaScript suggestion branches
remain with their owning slices.
