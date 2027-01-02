# CheckTypeArgsVerifier

Apache-2.0 modifications: this standalone verifier exercises the
`Checker/TypeArguments` slice against the pinned TypeScript v7.1.2 Go
implementation. It parses and binds real TypeScript and JavaScript fixtures,
resolves generic aliases and interfaces with complete, partial, and omitted
type-argument lists, and compares effective arguments, resolved type shapes,
defaults, constraints, cache identities, and diagnostics with a temporary Go
overlay of the read-only upstream checker.

The differential corpus covers plain and chained defaults, defaults that invoke
another generic alias, forward and circular defaults, JavaScript `any`/empty
object coercions, declaration constraints and `any`-to-`unknown` mapping,
direct `fillMissingTypeArguments` edge cases, and type-parameter lookup. A final
scenario parses declarations from the real bundled
`lib.es2015.iterable.d.ts` corpus and checks omitted iterator defaults.

Run it from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checktypeargs -Upstream .reference/TypeScript/tsc/internal
```

The verifier assembly is `CheckTypeArgsVerifier`.
