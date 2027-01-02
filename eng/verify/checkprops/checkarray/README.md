# CheckPropsCheckArrayVerifier

Apache-2.0 modifications: this verifier checks the single shared
`GetIndexedAccessTypeOrUndefined` implementation used by
`Checker/ArrayLiterals`, `Checker/PropertyAccess`, and `Checker/IndexedAccess`.

It parses and binds real tuple (including variadic), union-index, optional-chain,
and interface index-signature sources. It initializes the shared checker globals
without replacing their initialized object or array types, then enters element
fixtures through `Checker.CheckExpression`
-> `CheckExpressionWorker` -> `CheckIndexedAccess`, and runs the no-access-node
indexed-query entry against the pinned Go checker. Go element fixtures enter
through `checkExpression` -> `checkExpressionWorker`. The verifier compares type
flags, display text, diagnostics, message chains, related information, and UTF-8
byte ranges. Go runs through a temporary overlay of the read-only upstream tree.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkprops/checkarray -Upstream .reference/TypeScript/tsc/internal
```

The project references the real Core project and uses the unique assembly name
`CheckPropsCheckArrayVerifier`.
