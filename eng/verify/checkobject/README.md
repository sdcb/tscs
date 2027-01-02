# Check object verification

Apache-2.0 modifications: standalone differential verification for the
`Checker/ObjectTypes` slice ported from Microsoft TypeScript v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The pinned upstream input is
`.reference/TypeScript/tsc/internal`.

The verifier uses the unique assembly name `CheckObjectVerifier` and references
the real `TypeScriptCS.Core` project. A narrow
`InternalsVisibleTo("CheckObjectVerifier")` declaration in
`src/TypeScriptCS.Core/Checker/ObjectTypes/AssemblyInfo.cs` exposes the internal
checker contracts without reflection or dynamic code.

The C# transcript and Go overlay oracle construct matching checker states and
compare 185 observations covering:

- ordered type-literal members, reserved/type-only filtering, cached `GetMembers`
  tables, late-binding-container member caches, and property types;
- anonymous object resolution, global Object/Function/CallableFunction/
  NewableFunction augmentation, and call/construct signature slices;
- generic reference resolution, shared member layouts, lazy property slots,
  instantiated versus unchanged symbols, inherited members, this-argument
  composition, cached layout properties, shared signature instantiation, and
  shared index-info instantiation;
- union/intersection property synthesis, optional/readonly/access flags,
  non-uniform property types, partial-property filtering, and cache identity;
- exact, applicable, numeric-string, late-bound, multi-signature, union, and
  intersection index queries;
- apparent types for primitives, object constraints, `object`, `unknown`, and
  strict-null mode;
- direct `ResolveStructuredTypeMembers` delegation for mapped types and mapped
  candidate lookup through `GetPropertiesOfType`;
- cached mapped apparent types, including self identity for non-generic mapped
  types and repeat-lookup identity;
- generic homomorphic mapped types over tuple constraints, including tuple
  element instantiations, included `readonly`/optional modifiers, cached
  apparent-type identity, and the recursive generic mapped-modifier branch;
- nested mapped modifier inheritance for preserved and cleared
  `readonly`/optional flags, mapped check flags, and synthetic origin identity;
- a declaration-backed class without `extends` entering the shared base-type
  resolution state machine and publishing its empty base-type cache;
- aliased value/type meanings and type-only alias exclusion through the shared
  alias-resolution slice.

The verifier also parses and binds 16 real TypeScript fixtures and compares 324
additional observations for the interface `extends` path: the real
`TypeReference` symbol resolver, base ordering, generic and `this` type
arguments, qualified names, alias intersections, unconstrained type
parameters, invalid alias-to-primitive bases, missing names, self and indirect
cycles, diamonds, merged declarations, class bases, strict-null arguments,
inherited property tables, repeated-call identity, base-type cache flags, and
UTF-8 diagnostic positions and message payloads. Without corpus arguments the
run compares 466 observations total.

Vue and Hono corpus roots can be supplied with `--vue-root`/`--hono-root` or
`TSCS_OBJECT_VUE_ROOT`/`TSCS_OBJECT_HONO_ROOT` (with `TSCS_COMPUTED_*` accepted
as fallback environment names). Each parsed interface declaration with an
extends clause is discovered from real bound symbols; merged declarations are
deduplicated by symbol identity. On the locked corpora the verifier compares 56
of 74 Vue candidates and 54 of 68 Hono candidates, producing 28,014 total
observations. The remaining 18 Vue and 14 Hono candidates are explicitly
skipped because their imported base aliases need `Checker.AttachProgramGraph`,
which is outside this slice; skips are reported separately and never counted
as passes.

For nested intersection constituents, the type transcript masks only the
`MembersResolved` cache bit because the adjacent `Relations.GetReducedType`
slice does not yet run upstream property-never probing. Top-level object flags
and all base type, symbol, argument, order, identity, property, and diagnostic
observations remain exact. Primitive keyword bases such as `extends string`
hit a separate `NameResolution` diagnostic gap; the curated invalid-base case
uses a same-file alias to a primitive so it exercises this slice's validity
check and diagnostic directly.

Every boolean in the original synthetic transcript is asserted to be true
before comparison, so a shared setup mistake cannot silently pass as two
`false` values. The real-source interface transcript compares exact `true` and
`false` values, including positive identity and cache assertions. The Go oracle
runs in a temporary directory with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and
`GOPROXY=off`; the upstream tree is never modified.

The verifier runs against the merged mainline checker slices and confirms that
the object-type partial members share their real implementations without
duplicate helper definitions.

Run from the repository root with serialized MSBuild and no node reuse:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/checkobject/CheckObjectVerifier.csproj -c Release -m:1 -nr:false
dotnet exec eng/verify/checkobject/bin/Release/net11.0/CheckObjectVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Include the locked corpora in the same differential process with:

```powershell
dotnet exec eng/verify/checkobject/bin/Release/net11.0/CheckObjectVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --vue-root <vue-root> `
  --hono-root <hono-root>
```
