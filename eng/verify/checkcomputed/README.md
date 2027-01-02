# Check computed verification

Apache-2.0 modifications: standalone differential verification for late-bound
computed property symbols, computed property name checking, and computed index
signatures ported from Microsoft TypeScript v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The pinned upstream input is
`.reference/TypeScript/tsc/internal`.

The verifier uses the unique assembly name `CheckComputedVerifier`, references
the real `TypeScriptCS.Core` project, and is the sole new target of the exact
`InternalsVisibleTo("CheckComputedVerifier")` declaration in
`src/TypeScriptCS.Core/Checker/ObjectTypes/AssemblyInfo.cs`. It uses no
reflection or dynamic code.

The C# transcript and Go overlay oracle run the same strict and loose curated
fixtures through the real parser, binder, and checker. They compare ordered,
insertion-preserving member tables, late-bound symbol identity and links,
computed declaration names, flags, check flags, name types, value types,
computed index signatures with readonly aggregation and sibling properties,
explicit index-signature priority, accessor merging, method/property conflicts,
class static versus instance exports, merged class/namespace export tables, and
TS2464 computed-property diagnostics with UTF-8 byte ranges.

Curated fixtures cover literal early-bound computed names, string and numeric
literal identifiers, unique symbols, enum property-access names, duplicate late
names, method/property conflicts, string/number/symbol/union/any computed index
signatures, readonly aggregation, explicit index priority, invalid boolean and
nullable names, invalid `in` expressions, class instance/static separation,
getter/setter merging, type literals, and object literals.

The Go oracle runs only in a temporary directory with `GOTOOLCHAIN=go1.27.4`,
`GOWORK=off`, and `GOPROXY=off`; `oracle_hook.go` is added to the pinned upstream
checker package through Go's `-overlay` facility, so the upstream directory is
never modified.

Run the curated differential check from the repository root with serialized
MSBuild and no node reuse:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/checkcomputed/CheckComputedVerifier.csproj -c Release -m:1 -nr:false
dotnet exec eng/verify/checkcomputed/bin/Release/net11.0/CheckComputedVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Real locked corpora can be exercised by passing explicit roots or setting
`TSCS_COMPUTED_VUE_ROOT` and `TSCS_COMPUTED_HONO_ROOT`. Each corpus source file
is parsed and bound, every container declaration with a computed member is
discovered, and every container whose computed-name resolution is supported by
the current checker slices is compared line-for-line with the Go oracle:

```powershell
dotnet exec eng/verify/checkcomputed/bin/Release/net11.0/CheckComputedVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --vue-root <vue-root> `
  --hono-root <hono-root>
```

On the locked corpora (125 Vue files and 157 Hono files), the current slices
compare 13 of 29 Vue computed containers and 2 of 23 Hono computed containers
line-for-line with Go. The remaining real containers are reported explicitly as
skipped with their owning slice boundary: cross-module alias resolution without
an attached program graph, identifier flow across a function or module
boundary, call-expression narrowing, flow effects, or object-literal methods.
Skipped containers are never counted as passing observations.
