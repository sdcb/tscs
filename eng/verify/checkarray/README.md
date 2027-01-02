# CheckArrayVerifier

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This verifier exercises `Checker/ArrayLiterals` through the production
ProgramGraph and Checker.Program path. Each fixture loads the real bundled ES5
library declarations, so `Array` and `ReadonlyArray` come from the bound
`lib.es5.d.ts` interfaces. The verifier invokes `Checker.CheckArrayLiteral`
directly because dispatch from `CheckExpressionWorker` belongs to the
`Checker/Expressions` module.

Cases cover normal and empty arrays, mixed unions, force-tuple mode, `as const`
and `<const>` assertions, nested const propagation, array and tuple spreads,
spread normalization inside const and tuple contexts, contextual array and tuple
annotations, readonly selection, omitted elements with and without
`exactOptionalPropertyTypes`, signed numeric literals, repeated-call identity,
identifier array/tuple spreads, contextual literal and nested-array typing, and
strict-versus-loose empty-array element types. Every semantic observation is
compared with a temporary read-only-upstream Go overlay that calls the pinned
Go `checkArrayLiteral`.

The verifier also checks explicit boundaries for missing real global library
declarations and subtype reduction between structured array element types (the
full structured subtype-relation slice). A direct C# integration check confirms
that ordinary object-literal elements flow through the unified ObjectLiterals
checker and preserve array-literal flags across repeated checks.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkarray -UpstreamRoot ../upstream/tsc/internal
```
