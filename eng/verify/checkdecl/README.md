# CheckDeclVerifier

Apache-2.0 modifications: this verifier exercises the C# variable-declaration
checker slice against the pinned Go `checkVariableDeclaration` path. It parses
and binds real source files, checks explicit primitive, literal, union, and
intersection annotations plus unannotated `let`/`const` inference, literal and
union widening, template initializers, and strict `noImplicitAny` ordinary
initializers. It compares symbol types, symbol/type/expression links, assignability
cache state, and strict/loose relation failures, and verifies that `AutoType`,
`AutoArrayType`, and other unported declaration branches throw
`NotSupportedException`.

Run it from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkdecl -Upstream .reference/TypeScript/tsc/internal
```

The verifier creates a temporary Go overlay against the read-only upstream and
never writes into that tree. Its assembly name is `CheckDeclVerifier`.
