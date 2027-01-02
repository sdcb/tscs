# CheckFlowVerifier

`CheckFlowVerifier` differentially verifies the `Checker/Flow` slice against the
locked Go compiler source at `.reference/TypeScript/tsc/internal`.

Each fixture is parsed and bound by the C# parser and Binder, and the trailing `x`
reference is evaluated with `Checker.GetFlowTypeOfReference` using the real flow node
attached by the Binder. The same complete source is parsed, bound, and evaluated by
the upstream Go `getFlowTypeOfReference` through a temporary `go run -overlay` copy
of `oracle_hook.go`; no upstream file is modified.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkflow
```

The suite compares type kind, flags, object flags, literal freshness/value, and union
constituents for assignment narrowing, declaration initializers, `typeof`, strict and
loose null checks, truthiness, logical conditions, compound assignment, and if/else
merging. It also asserts explicit `NotSupportedException` failures for switch-clause,
loop, call-condition, property-condition, and array-mutation flow paths.
