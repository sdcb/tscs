# CheckDeclVerifier

Apache-2.0 modifications: this verifier exercises the C# variable-declaration
checker slice against the pinned Go `checkVariableDeclaration` path. It parses
and binds real source files, checks explicit primitive, literal, union, and
intersection annotations plus unannotated `let`/`const` inference, literal and
union widening, template initializers, and strict `noImplicitAny` ordinary
initializers. An unresolved call initializer (`make()`) is checked through the
shared invocation path and compared with the real TS2304 Go diagnostic.
Declaration type annotations exercise real interface/alias/local
type-parameter, class, and namespace-qualified interface resolution, eager
generics and constraints, default and partially omitted generic interface
arguments, TS2314/TS2707 arity diagnostics with error-type identity and exact
UTF-8 ranges, arrays, tuples, simple object and
function/constructor types, `typeof` queries, `readonly` operators, and
`unique symbol` annotations. Unique-symbol fixtures retain the original
`let x: unique symbol;` grammar sample, compare valid ambient const and
parenthesized declarations against Go, and verify distinct cached unique types,
declaring-symbol identity, and upstream symbol-ID naming. It compares
symbol types, symbol/type/expression links, assignability cache state,
strict/loose relation failures, and non-TS2322 diagnostic code, category, UTF-8
range, formatted message and related information against Go. It also verifies
that `AutoType`, `AutoArrayType`, and other unported declaration branches throw
`NotSupportedException`.

Run it from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkdecl -Upstream .reference/TypeScript/tsc/internal
```

The verifier creates a temporary Go overlay against the read-only upstream and
never writes into that tree. Its assembly name is `CheckDeclVerifier`.
