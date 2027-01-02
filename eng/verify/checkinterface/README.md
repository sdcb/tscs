# CheckInterfaceVerifier

Apache-2.0 modifications: this standalone verifier compares the
`Checker/InterfaceChecking` slice with the pinned TypeScript v7.1.2 Go checker.

The C# side parses and binds real source fixtures, invokes
`CheckInterfaceDeclaration` and `CheckTypeAliasDeclaration` on top-level
declarations, and records diagnostic code, category, UTF-8 byte range, message key,
rendered text, message chain, related information, and declared-interface cache
state. The Go side uses the same parsed fixtures through a temporary read-only
upstream overlay and invokes the production `checkInterfaceDeclaration` and
`checkTypeAliasDeclaration` functions on a checker initialized with matching
objects, relations, and name-resolution state.

The differential corpus covers interface and type-alias grammar, type parameters,
constraints and defaults, partially supplied and omitted defaulted generic
arguments, dependent defaults, nested generic conditional alias instantiation,
reserved names, merged export/local diagnostics, compatible heritage and base
resolution, inherited property identity, duplicate properties and index
signatures, index constraints, rest-parameter assignability for arrays, readonly
arrays, tuples, and invalid annotations, call/construct/method/property members,
supported type nodes, circular aliases, intrinsic aliases, bound union and
intersection alias metadata, generic union alias type arguments, cached
type-node/declared-type identity, type-literal properties and index signatures,
function and constructor types, callable and constructable alias signatures,
resolved property/signature/parameter/return/index shapes, and no-implicit-any
diagnostics. Conditional types, including empty type literals in true branches,
infer type parameters and supported inferred constraints, nested type-alias
instantiation, `keyof` over interfaces/type literals, valid and invalid indexed
accesses, and valid/invalid `unique symbol` properties are compared with Go.
Mapped-type interface properties and aliases are compared for valid and invalid
key constraints, `any` and generic `keyof T` keys, `T[K]` templates, constrained
type-parameter keys, key remapping, grammar errors, missing templates under
noImplicitAny, and resolved mapped object flags, modifiers, properties, symbols,
and property types through the shared MappedTypes implementation.
Computed method signatures on type literals are compared with Go for both
literal and late-bound identifier names, including resolved property names,
symbol flags, check flags, and property types. Unsupported dependency
boundaries are asserted to throw explicit `NotSupportedException` instances
whose messages identify the missing subsystem; the original
`interface I { ["x"]: string; }` sample explicitly checks the `computed
interface member names` boundary.

Run it from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkinterface -Upstream .reference/TypeScript/tsc/internal
```

The project assembly name is `CheckInterfaceVerifier`, matching the directory and
the exact `InternalsVisibleTo` grant in `Checker/InterfaceChecking`.
