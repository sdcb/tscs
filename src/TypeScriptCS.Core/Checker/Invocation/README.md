# Checker invocation slice

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This slice connects parsed `CallExpression` nodes, including optional-chain
calls, to the shared checker state. It checks the callee through
`Checker/Expressions`, resolves call signatures through `Checker/Calls`, caches
the result in `SignatureLinks`, and returns the resolved signature's type
through `Checker/Symbols`.

Common call diagnostics are reported from the same relation and arity checks
used during overload resolution: TS2345 argument mismatches, TS2554 fixed-arity
errors, TS2555 rest-arity errors, TS2344 constraint failures, TS2558 explicit
type-argument arity errors, overload failure chains, and related
missing-argument information.

Generic calls reuse the shared `Checker/Inference` helpers for contextual
return inference, argument inference, constraints, signature instantiation, and
overload-failure instantiation. Explicit type arguments are resolved through
the shared type-node and inference constraint paths. Generic non-array rest
inference, spread arguments, and complete non-callable-target diagnostics remain
explicit unsupported boundaries.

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

Optional-chain calls follow Go `resolveCallExpression` and `isCallChain`:
the callee expression is checked first, `getOptionalExpressionType` removes the
optional marker before non-null checking, and the outermost or inner call-chain
flag selects cached signature clones through `ReorderCandidates` and
`getOptionalCallSignature`. `getReturnTypeOfSignature` then preserves the
optional marker or adds the final `undefined`. Direct `f?.()`, nullable unions,
optional method and element callees, nested chains, generic optional calls,
optional receiver normalization for explicit `this`, arity failures, overload
failures, untyped calls, error callees, and valid union-typed arguments are
covered. Calls without call signatures and non-object optional targets still
fail explicitly until invocation diagnostics own those branches.

Deprecated-call suggestions follow Go `checkDeprecatedSignature` and reuse the
existing `Checker/Declarations` machinery: `IsDeprecatedDeclaration`,
`GetDeprecatedSuggestionNode`, `AddDeprecatedSuggestionWorker`, and
`GetJSDocDeprecatedTag`. The invoked entity name is derived with
`tryGetPropertyAccessOrIdentifierToString`, and the diagnostic carries the
printer-compatible signature string. Leaf type nodes reuse `Checker/TypeDisplay`;
function and overloaded call-signature types are constructed locally for the
display. Deprecated direct functions and methods, function-valued properties,
element calls, generic instantiations, default and rest parameters, optional
callbacks, explicit `this` parameters, predicates, overload selection, namespace
members, optional deprecated methods, and UTF-8 locations are covered. Property
and element access callees port the upstream deprecation suggestion check around
the existing access slices.

Deprecated-call signature display rejects tuple-rest expansion, binding-pattern
parameters, modified type parameters, recursive types, and signatures that
reach the default truncation budget instead of returning an approximated
message. Direct `super()`/`import()` calls and deprecated `NewExpression`
suggestions remain explicit boundaries; super property and method accesses use
the shared `Checker/ThisExpressions` and property-access dispatch before call
resolution.

Relation elaboration chains for an invalid union-typed argument produced by a
nested optional call remain owned by `Checker/Relations`; this slice verifies
the accepted union-typed argument path and leaves that diagnostic-depth gap
explicit for the relation slice.
