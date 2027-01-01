# Collections verification

This verifier compiles the actual files under `src/TypeScriptCS.Core/Collections/` with trimming and Native AOT analyzers enabled, then runs the ten collections verification groups. It covers insertion order, shallow clone and reference identity, delete/reinsert behavior, default key/value semantics, copy-on-write scopes, multimap order, nil-set behavior, concurrent map/set operations, and ordered JSON serialization and deserialization.

The JSON cases exercise the default AOT-safe path, explicit `JsonTypeInfo<T>` metadata from a source-generated `JsonSerializerContext`, explicit key metadata, and value delegates with `ref Utf8JsonReader`. Upstream behavior comes from the read-only TypeScript v7.1.2 Go source at `.reference/TypeScript/tsc/internal/collections`.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/collections/CollectionsVerifier.csproj -c Release -m:1 -nr:false
dotnet run --project eng/verify/collections/CollectionsVerifier.csproj -c Release --no-build --no-restore
```

The verifier links the production collection source files directly instead of copying them. Build outputs are ignored and disposable.
