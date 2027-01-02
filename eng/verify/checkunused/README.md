# CheckUnusedVerifier

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), with an offline differential
verifier for `Checker/UnusedChecking`.

The verifier runs 24 cases against the pinned Go implementation. Full-program
cases build the same real `Program`-bound checker on both sides and call
`GetDiagnostics` / `GetSuggestionDiagnostics` through the wired
`SourceChecking` path in repeated orders to verify option routing, collection
placement, UTF-8 ranges, message arguments, sorting, and the per-file
`unusedChecked` cache. Bound-only cases parse and bind real ASTs, then
differentially exercise the full `checkUnusedIdentifiers` switch for branches
whose surrounding type-checker slices are still pending: class private members,
getter/setter pairing, `#private` names, constructor parameter properties,
`using` and destructuring exemptions, ambient/parse-error suppression, type
parameters, `infer` parameters, function expressions, arrows, case blocks,
for statements, namespaces, class expressions, and class static blocks.
Synthetic reference flags are added only to the bound cases that need to
distinguish referenced declarations.

Only unused diagnostic codes (`6133`, `6138`, `6192`, `6196`, `6198`, `6199`,
and `6205`) are compared, isolating this slice from unrelated checker work. The
verifier also asserts expected error and suggestion code sequences before
comparing every emitted diagnostic field with the Go oracle.

The project uses the unique assembly name `CheckUnusedVerifier` and a
build-scoped friend target granting its project reference access to the real
internal checker. Its `verify.json` declares the pinned upstream Go sources.

Run it through the repository verifier:

```powershell
pwsh eng/verify/run.ps1 checkunused -Configuration Release
```

Or directly with an explicit upstream internal directory:

```powershell
dotnet run --project eng/verify/checkunused/CheckUnusedVerifier.csproj -c Release -- --upstream .reference/TypeScript/tsc/internal
```
