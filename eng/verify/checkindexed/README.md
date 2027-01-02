# Checker indexed-access verifier

Source: microsoft/TypeScript v7.1.2, commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`,
`.reference/TypeScript/tsc/internal/checker/checker.go`.
Apache-2.0 modifications: standalone differential verification for
TypeScriptCS `Checker/IndexedAccess`.

The verifier references the real `TypeScriptCS.Core` project and uses the
narrow `InternalsVisibleTo("CheckIndexedVerifier")` declaration beside the
indexed-access slice. It parses and binds real source text through the
production parser and binder, resolves named interfaces and type aliases
through the real `NameResolution`, `Symbols`, `ObjectTypes`, `Types`, and
`TypeNodes` slices, and compares the resulting observations with the pinned Go
checker through a temporary `-overlay` hook. Nothing is written under the
upstream tree. The standalone checker supplies the empty resolved global
`Object` type needed to detect absent properties without fabricating a
standard-library surface.

The differential transcript covers:

- indexed-access and `keyof` AST entry points with shared `TypeNodeLinks`
  caching and UTF-8 source spans;
- type-literal and named interface properties, string and numeric property
  names, readonly and optional members, Unicode names,
  and missing-property or invalid-key diagnostics;
- strict-null and exact-optional-property modes, union key reads, writing
  access intersections, `any`, `never`, and `unknown` keys;
- concrete string and number index signatures, mixed property/signature key
  sets, `keyof` across unions and a real object intersection built through
  `Types`, and cached property key sets;
- generic `keyof` and indexed-access deferral, persistent access-flag masking,
  upstream cache keys, `StringsOnly` cache separation, object and index
  parameter constraints, absent constraints, and recomputation identity;
- deferred key validation against `keyof T`, including the accepted key
  identity and the `2536` invalid-index diagnostic and error-type result;
- unchecked indexed-access expression-position undefined insertion and its
  identity with persistent `IncludeUndefined` queries.

Three additional assertions confirm that mapped-type `keyof` uses the unified
constraint entry and preserves its generic index identity, while expression
element access resolves through the shared property path and deprecated-property
indexed access fails explicitly instead of returning a fabricated type.

Computed property-name late binding, expression-access side effects,
reference-marking and flow-sensitive element-access checks, and deprecation
suggestion chains remain outside this type-level slice and fail explicitly
instead of returning a substitute type. The existing
`Checker/TypeNodes` dispatch still owns the top-level switch arms; the two
entry points in `IndexedAccess` preserve the upstream node resolution and share
the same `TypeNodeLinks` cache so that dispatch wiring is a direct delegation.

Run from the repository root with serialized MSBuild and no node reuse:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet build eng/verify/checkindexed/CheckIndexedVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
pwsh eng/verify/run.ps1 -Name checkindexed -UpstreamRoot .reference/TypeScript/tsc/internal -Configuration Release
```
