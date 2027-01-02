# CheckArrayVerifier

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This verifier exercises `Checker/ArrayLiterals` through the production
ProgramGraph and Checker.Program path. Each fixture loads the real bundled ES5
library declarations, so `Array` and `ReadonlyArray` come from the bound
`lib.es5.d.ts` interfaces. The verifier enters through
`Checker.CheckExpressionEx`, unwrapping a directly enclosing const assertion
when present, so both the normal worker dispatch and `CheckArrayLiteral` run.

Cases cover normal and empty arrays, mixed unions, force-tuple mode, `as const`
and `<const>` assertions, nested const propagation, a non-const `as number[]`
assertion on an array element, array and tuple spreads,
spread normalization inside const and tuple contexts, contextual array and tuple
annotations, readonly selection, omitted elements with and without
`exactOptionalPropertyTypes`, signed numeric literals, repeated-call identity,
identifier array/tuple spreads, contextual literal and nested-array typing, and
strict-versus-loose empty-array element types. It also covers contextual arrays
inside object properties, arrays in conditional branches, and object elements
whose readonly literal typing propagates through an enclosing const assertion.
Mapped contextual types exercise both branches of the shared mapped-type
predicate. A concrete mapped property advances to the separate
`IsCircularMappedProperty` boundary, and a generic homomorphic mapped element
type advances to the contextual mapped-property instantiation boundary.
Every semantic observation is compared with a temporary read-only-upstream Go
overlay that enters the pinned Go expression worker for the same node.

The verifier also checks explicit boundaries for missing real global library
declarations and subtype reduction between structured array element types (the
full structured subtype-relation slice). Two direct C# integration checks
confirm that ordinary and const-asserted object-literal elements flow through
the unified ObjectLiterals checker and preserve array-literal flags and
readonly literal typing.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkarray -UpstreamRoot ../upstream/tsc/internal
```
