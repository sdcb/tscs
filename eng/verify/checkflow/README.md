# CheckFlowVerifier

`CheckFlowVerifier` differentially verifies the `Checker/Flow` slice against the
locked Go compiler source at `.reference/TypeScript/tsc/internal`.

Each flow fixture is parsed and bound by the C# parser and Binder, and the trailing `x`,
`x.p`, or `x[k]` reference is evaluated with `Checker.GetFlowTypeOfReferenceEx` using
the real flow node attached by the Binder. Symbol fixtures call
`Checker.GetTypeOfSymbol` on the declared variables and compare resolved types plus
error and suggestion diagnostics.
The same complete source is parsed, bound, and evaluated by the upstream Go checker
through a temporary `go run -overlay` copy of `oracle_hook.go`; no upstream file is
modified.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkflow
```

The suite compares type kind, flags, object flags, literal freshness/value, and union
constituents for assignment narrowing, declaration initializers, `typeof`, strict and
loose null checks, truthiness, logical conditions, compound assignment, if/else
merging, while/do-while/for loop-label fixed-point convergence, nested loops, repeated
queries that reuse the loop cache, dotted and element-access cache-key paths (including
constant entity-name keys, stable mutable keys, and the assigned-key non-dotted
fallback), `NoImplicitAny` auto typing, empty evolving arrays, array-mutation flow for
declared unions and evolving arrays (`push`, `unshift`, and numeric element assignments,
while non-numeric element assignments leave the evolving type unchanged), variable
initializer inference, circular-inference diagnostics, and aliased conditional
identifier inlining. Alias cases assert their C# result shapes independently before
differential comparison and cover positive, negative, and negated branches; `typeof`,
null, literal, and truthy initializers; the five-level cap; annotated and mutable-alias
fallbacks; assignment-marking fallback; function-local mutable references; and
non-assigned parameters. It also compares generic and `NoInfer` constraint
substitution in property, call, contextual, ordinary, union, and inferential
positions, including preservation of generic-index element accesses in the
`valid-keyof-constraint` fixture and substitution when the constraint is nullable
in `invalid-keyof-constraint`. Diagnostic code, category,
UTF-8 byte range, message text, order, and count are compared for the symbol cases. It
also asserts explicit `NotSupportedException` failures for switch-clause,
call-condition, and property-condition flow paths.

Run directly against the sibling read-only upstream checkout with:

```powershell
pwsh eng/verify/run.ps1 -Name checkflow -UpstreamRoot ../upstream/tsc
```
