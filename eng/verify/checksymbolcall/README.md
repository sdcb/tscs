# Check global Symbol call verification

Apache-2.0 modifications: standalone differential verification for the global
`Symbol` call and unique-symbol freshness slice ported from Microsoft TypeScript
v7.1.2 (`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The pinned upstream input is
`.reference/TypeScript/tsc/internal`.

The verifier uses the unique assembly name `CheckSymbolCallVerifier`, references
the real `TypeScriptCS.Core` project, and is the sole new target of the exact
`InternalsVisibleTo("CheckSymbolCallVerifier")` declaration in
`src/TypeScriptCS.Core/Checker/Invocation/AssemblyInfo.cs`. It uses no reflection
or dynamic code.

The C# transcript and Go overlay oracle run the same fixtures through the real
Program, parser, binder, and checker. They compare call-expression result types,
unique-symbol names and canonical identifier suffixes, declaration-symbol
attachment, declaration-type identity, signature return types, cache identity on
repeated checks, computed property names and name types, and UTF-8 diagnostic
ranges.

Curated fixtures cover global `Symbol()` and `Symbol.for()` calls, parenthesized
calls and declarations, explicit `unique symbol` annotations, const/let/var and
assignment contexts, static readonly and other class properties, direct calls,
parameter shadowing, aliases, member calls, parenthesized callees, property-chain
calls, missing global `Symbol`, non-Symbol globals, and computed interface, type
literal, and object-literal properties keyed by the resulting unique symbols.

Run the curated differential check from the repository root with serialized
MSBuild and no node reuse:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/checksymbolcall/CheckSymbolCallVerifier.csproj -c Release -m:1 -nr:false
dotnet exec eng/verify/checksymbolcall/bin/Release/net11.0/CheckSymbolCallVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Locked corpora can be exercised with `--vue-root` and `--hono-root` or
`TSCS_SYMBOLCALL_VUE_ROOT` and `TSCS_SYMBOLCALL_HONO_ROOT`. Each source file is
scanned for syntactic `Symbol(...)` and `Symbol.for(...)` calls, and every such
call whose surrounding expression is supported by the current checker slices is
compared directly with the Go oracle. When the repository's locked-corpus SHA-256
manifests are present, the verifier selects exactly those 125 Vue and 157 Hono
sources and validates their hashes before comparison. Unsupported expressions
are reported as explicit skips and are never counted as passing observations.

The Go oracle runs only in a temporary directory with `GOTOOLCHAIN=go1.27.4`,
`GOWORK=off`, and `GOPROXY=off`. Its overlay files add the oracle entry points to
the pinned upstream packages without modifying the upstream checkout.
