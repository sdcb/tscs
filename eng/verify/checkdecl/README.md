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
`unique symbol` annotations, and template literal types. It also compares
concrete and generic-alias conditional types, concrete indexed accesses over
interfaces, type literals,
arrays and index signatures, missing-property and missing-object diagnostics,
and mapped types with literal/union/number/invalid keys, readonly/optional
modifiers, key remapping, `keyof` constraints, grammar-member TS7061, invalid
constraint/name TS2322 failures, missing-template TS7039 under `noImplicitAny`,
and invalid-position `infer` TS1338. Unique-symbol fixtures retain the original
`let x: unique symbol;` grammar sample, compare valid ambient const and
parenthesized declarations against Go, and verify distinct cached unique types,
declaring-symbol identity, and upstream symbol-ID naming. It compares
symbol types, symbol/type/expression links, assignability cache state,
strict/loose relation failures, and non-TS2322 diagnostic code, category, UTF-8
range, formatted message and related information against Go. The original
`let { x }: any = null;` binding-pattern declaration sample is compared
positively against Go in strict and loose modes. It also verifies that
`AutoType`, `AutoArrayType`, and other unported declaration branches throw
`NotSupportedException`, including inference-context conditional types,
deferred generic indexed-access relation checks, and the retained declaration
and grammar boundaries above. The `valid-template-literal-type`
and `invalid-template-literal-type` fixtures compare Go and C# text segments,
placeholder type identity, node-link identity and allocation counts, the
invalid placeholder's deferred TS2322 failure at the span type node, and the
upstream fallback to `string`. The fixture list is
mirrored in `Program.cs` and the checked Go overlay `oracle.go`; the verifier
also initializes the same upstream primitive
key unions (`string | number | symbol`, `string | number`) on both sides so type
identity and allocation order stay comparable.

Run it from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkdecl -Upstream .reference/TypeScript/tsc/internal
```

The verifier creates a temporary Go overlay against the read-only upstream and
never writes into that tree. Its assembly name is `CheckDeclVerifier`.
