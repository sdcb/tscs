# CheckSymbolsVerifier

Apache-2.0 modifications: this verifier exercises the C# symbol-to-type path
against the pinned Go implementation. It parses and binds real TypeScript
declarations, compares `GetTypeOfSymbol` results and type identities across
strict-null, exact-optional, and catch-variable configurations, verifies value
link, symbol-node, declared-type, type-alias, and type-node link caching, and
checks that unported paths fail explicitly.

The corpus covers explicit type aliases (forward chains, exported and block
local aliases, eager generic instantiations, bound union-alias metadata, nested
generic aliases with parenthesized hosts, local host precedence, imported alias
targets, self and mutual circularity),
interfaces (non-generic declarations, eager and deferred generic references,
required/defaulted/partial type-argument filling, and TypeScript arity
diagnostics), annotated function and method symbols, interface member
tables, callable interfaces, overloaded function and method signatures,
parameter and return types, simple identifier `typeof` queries, missing names,
diagnostic deduplication, numeric/string/mixed enums, namespace and ambient
modules, shorthand ambient modules, merged enum/namespace and
function/namespace symbols, and multi-file script declaration merging with
cross-file export tables, class declared types and references (including
generic references, outer type parameters, and non-generic argument
diagnostics), and interface heritage this-type analysis across simple,
multiple, generic, `this`-bearing, and qualified base interfaces, plus class
value symbols (static properties and methods, prototype property type, explicit
and default generic construct signatures, inherited static members, and
`typeof` cache identity). Diagnostic code, category, UTF-8 byte range, key,
and rendered English text are compared with the pinned Go checker. Warm-cache
observations call the shared `GetTypeFromTypeNode` entry directly, so the
verifier covers the integrated `Checker/TypeNodes`, `Checker/Symbols`, and
`Checker/NameResolution` path over the canonical checker diagnostics collection.
Additional direct checks verify cached function/interface type and signature
identity, nested alias symbol and type-argument propagation, cache identity,
the reused `GetSignatureFromDeclaration` path, and explicit failure for
return-type body inference without caching a partial signature result.
Generic interface checks compare required and defaulted arity errors, omitted
arguments, and the former negative samples against Go, then cover JavaScript
implicit-any suppression and truncation as well as `noImplicitAny` TS2314,
TS8026, and TS8027 diagnostics while retaining the permissive JavaScript
reference after an arity error.
Module/enum checks cover enum index info, nested exports, ambient-module any
types, and merged declaration export tables without duplicating the shared
member, enum, module, or Program merge implementations.
Class/interface declaration checks verify this-type allocation and identity,
generic reference targets, outer type-parameter ordering, qualified heritage
resolution, and deduplicated TS2315 diagnostics.
Class value-symbol checks verify anonymous static object identity, static
property/method types, prototype references, derived inherited statics,
construct signatures, and generic default constructors.
A mapped-property fixture exercises the production mapped-symbol dispatch
across strict, exact-optional, and loose configurations, while a synthetic
malformed mapped symbol verifies the explicit missing-containing-type invariant
without caching a partial result.

Run it from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checksymbols -Upstream .reference/TypeScript/tsc/internal
```

The verifier builds a temporary Go overlay against the read-only upstream and
never writes into that tree. Its assembly name is `CheckSymbolsVerifier`.
