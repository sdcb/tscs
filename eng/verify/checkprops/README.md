# CheckPropsVerifier

Apache-2.0 modifications: this verifier exercises `Checker/PropertyAccess`
against the pinned Go checker. It parses and binds real TypeScript sources,
initializes the shared checker state, and enters every fixture through
`Checker.CheckExpression` -> `CheckExpressionWorker` -> the full property,
optional-chain, and element-access entries, matching Go `checkExpression` ->
`checkExpressionWorker`. It compares returned type flags, display text, sorted
diagnostics, diagnostic chains, related information, and UTF-8 byte offsets.

The corpus covers 30 fixtures and 277 differential observations over existing
and optional interface members, missing-property TS2339 and TS2551 suggestions
(including declaration-order tie breaking), readonly named and index writes,
strict-null entity and object diagnostics, optional-chain propagation, `any`,
string and number index signatures, `noPropertyAccessFromIndexSignature`,
`noUncheckedIndexedAccess`, named and missing literal element access, invalid
index keys, UTF-8 byte ranges with CJK and emoji text, and literal-null wrapper
paths. Five additional checks cover explicit unsupported boundaries, optional
marker identity, cached deferred generic indexed access, and deferred TS2339
deduplication. Go runs through a temporary
overlay of the read-only upstream tree; no upstream file is modified.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkprops -Upstream .reference/TypeScript/tsc/internal
```

The project references the real Core project and uses the unique assembly name
`CheckPropsVerifier`.
