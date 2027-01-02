# Checker/ThisExpressions verifier

Apache-2.0 modifications: offline differential verifier for the
`Checker/ThisExpressions` slice and the `ThisKeyword`/`SuperKeyword`
`CheckExpressionWorker` dispatch entries.

The verifier creates small fixtures from the checked-in case table, runs the
real C# parser, binder, Program, checker, and diagnostics, and runs the same
fixture through the pinned Go compiler using a temporary read-only overlay.
It compares complete diagnostics, related information, UTF-8 byte ranges,
semantic type descriptors, repeated type identity, and `TryGetThisTypeAtEx`
results.

Run it from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkthis -UpstreamRoot <path-to-tsc/internal>
```

The project uses only local upstream checkouts and cached Go/.NET toolchains.
