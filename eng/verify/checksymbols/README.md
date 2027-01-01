# CheckSymbolsVerifier

Apache-2.0 modifications: this verifier exercises the C# symbol-to-type path
against the pinned Go implementation. It parses and binds real TypeScript
declarations, compares `GetTypeOfSymbol` results and type identities across
strict-null, exact-optional, and catch-variable configurations, verifies value
link and type-node link caching, and checks that unported paths fail explicitly.

Run it from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checksymbols -Upstream .reference/TypeScript/tsc/internal
```

The verifier builds a temporary Go overlay against the read-only upstream and
never writes into that tree. Its assembly name is `CheckSymbolsVerifier`.
