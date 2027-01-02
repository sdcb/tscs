# Checker type display verification

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`) for TypeScriptCS.

This verifier exercises `Checker/TypeDisplay` against the real
`TypeScriptCS.Core` assembly and the pinned Go upstream checker. Its unique
assembly name is `CheckFormatVerifier`, matching the verifier directory.

The Go oracle is compiled offline with Go 1.27.4 (`GOTOOLCHAIN=go1.27.4`,
`GOWORK=off`, `GOPROXY=off`) through a temporary `-overlay` file. The overlay
adds `oracle_hook.go` to the upstream `checker` package only in the Go build's
virtual filesystem, so the hook calls the real constructors, `TypeToString`,
and `TypeToStringEx` without modifying the read-only upstream tree. The
verifier constructs matching checker types with the real C# factories and
compares every output line byte-for-byte. The standalone fixture supplies an
empty global table and nil global-library type resolvers to both manual
checkers so qualified fallback and generic-reference serialization execute
without Program initialization.

Coverage includes primitives, `any`, unknown, `never`, nullable types,
unresolved `any`, escapes and Unicode string literals, signed numeric and
bigint literals, NaN/infinities, fresh and regular boolean literals, unique
symbols, union ordering and simplification, nullable tails, raw intersections,
plain and `this` type parameters, arrays, readonly and generic-array flags,
empty/required/optional/rest/variadic/labeled/nested/readonly tuples, single
quote flags, node-builder and outer UTF-8 truncation, `NoTruncation`, and
verbosity truncation, resolved `{}` objects, basic property objects, optional
and readonly properties, special property names, nested empty objects, and
multiline object literals. Property nodes also cover object-literal
`PropertyAssignment` declarations (including the shape used by the
`invalid-object-destructuring` diagnostic), shorthand property declarations,
and destructuring `BindingElement` declarations. The 129 differential
observations also cover union, intersection, boolean, and `any` aliases; alias
type arguments; reserved and
internal alias names; the global `Array` alias special case; `InTypeAlias`;
fully qualified parent chains; level-zero expansion signaling and level-one
alias expansion; declared and generic references; nested, multiple, and union type
arguments; outer type-argument composition; instantiation-expression display;
parent-qualified names; colliding-name recovery; and Unicode symbol
names. It also parses a real source file to resolve a union, checks synthesized
node kinds/flags/UTF-8 spans for aliases and generic references, and verifies
explicit failures for enum, unnamed interface marker, unique-symbol
accessibility, and bare unresolved anonymous objects.

Run from the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet build eng/verify/checkformat/CheckFormatVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet eng/verify/checkformat/bin/Release/net11.0/CheckFormatVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The unified runner also discovers the directory from `verify.json`:

```powershell
pwsh eng/verify/run.ps1 -Name checkformat -UpstreamRoot .reference/TypeScript/tsc/internal
```

An explicit upstream checkout may be supplied with `--upstream` or
`-UpstreamRoot`. The temporary Go module is created under the system temp
directory and removed after each run.

## Deferred dependencies

- `ImportTypeNode`, module-specifier generation, and external-module/re-export
  alias selection remain explicit boundaries. Late-bound, computed, and
  indexed-access symbol references and unnamed class/interface markers also
  throw explicit `NotSupportedException`s.
- Enums, declared-enum expansion, mapped/template/conditional/indexed types,
  and object signatures, index signatures, accessors, methods, computed names,
  and complex anonymous members need their specialized node-builder slices and
  throw explicit `NotSupportedException`s here.
- `TypeToStringEx` consumes the shared checker-wide `CompilerOptions` binding;
  a standalone test checker with no attached options behaves as `TSUnknown`.
  Both `CompilerOptions.NoErrorTruncation` and `TypeFormatFlags.NoTruncation`
  are exercised.
- Go's byte truncation may split a non-ASCII UTF-8 scalar and return malformed
  bytes. The C# string API cannot represent that result, so the verifier tests
  ASCII/default/node-builder cuts and reports the invalid-scalar case as an
  explicit limitation.
- The basic printer dispatch lives in the owned `Checker/TypeDisplay` partial
  of the real `Checker`/`Printer` classes because this worktree predates the
  mainline `Printer.Types` integration. It composes the already ported writer,
  token, literal, expression, list, and comment implementations; replacing
  its entry call with the mainline type dispatch later should preserve output.
