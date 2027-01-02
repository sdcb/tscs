# CheckWidenVerifier

`CheckWidenVerifier` differentially verifies the `Checker/Symbols` object-literal
widening slice against the locked Go compiler source at
`.reference/TypeScript/tsc/internal` (or a sibling checkout supplied through the
verification runner).

Each fixture is parsed and bound from real TypeScript source. The C# verifier
checks the selected expressions with the real `Checker` and calls
`GetWidenedType` or `GetWidenedTypeWithContext`; the Go oracle runs the same
source through a real in-memory `compiler.Program`, the real checker expression
path, and `getWidenedType` / `getWidenedTypeWithContext`. The Go source is
extended only through a temporary `go run -overlay` file; the upstream tree is
never modified.

The transcript compares type flags, object flags, literal freshness, property
and index-info order, symbol flags and check flags, optional omitted properties,
root and child widening caches, retained JS-literal and non-inferrable flags,
nullable constituents, empty-object subtype reduction, computed property name
components, spread sibling exclusion, and strict, exact-optional, and loose
modes. Union fixtures combine real checked object-literal types with the
checker's exported `GetUnionType`, keeping the comparison focused on widening.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkwiden
```

When the upstream checkout is not at the default reference location, pass it
explicitly:

```powershell
pwsh eng/verify/run.ps1 -Name checkwiden -UpstreamRoot <path-to-tsc/internal>
```

The verifier currently compares 369 Go differential observations across 19
fixtures and performs 2 additional direct cache and no-op identity checks.
