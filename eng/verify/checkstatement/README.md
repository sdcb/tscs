# CheckStatementVerifier

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This verifier exercises `Checker/StatementChecking` through its independent
`CheckStatementsAndGetDiagnostics` wiring over a real ProgramGraph-bound
`Checker.Program` and `Checker.NewChecker`. It compares the C# snapshots against
the pinned Go compiler checker using a temporary overlay of the read-only upstream
internal packages. Snapshots include full diagnostic identity, category, UTF-8
byte positions, message key, arguments, related diagnostics, repeated-check
stability, and inferred unannotated variable types.

The differential cases cover `if`/`else` and literal truthiness, blocks,
`while`, `do`, `for`, `for...in`, array/tuple/string `for...of`, throw,
break/continue and duplicate labels, `switch` duplicate defaults and case
comparability, `with`, `try`/`catch`/`finally` and catch declaration grammar,
plus non-ASCII UTF-8 offsets. Separate C# checks assert explicit failures for
out-of-slice object truthiness, iterator protocol resolution, binding patterns,
for-of destructuring assignments, and unported statement dispatch.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkstatement -UpstreamRoot ../upstream/tsc/internal
```
