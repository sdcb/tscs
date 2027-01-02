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

Every boolean emitted by the C# transcript is asserted to be true before the
comparison, so a shared setup mistake cannot silently pass as two `false`
values. The Go oracle runs in a temporary directory with `GOTOOLCHAIN=go1.27.4`,
`GOWORK=off`, and `GOPROXY=off`; the upstream tree is never modified.

The verifier runs against the merged mainline checker slices and confirms that
the object-type partial members share their real implementations without
duplicate helper definitions.

Run from the repository root with serialized MSBuild and no node reuse:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/checkobject/CheckObjectVerifier.csproj -c Release -m:1 -nr:false
dotnet exec eng/verify/checkobject/bin/Release/net11.0/CheckObjectVerifier.dll --upstream .reference/TypeScript/tsc/internal
```
