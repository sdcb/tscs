# Span map verification

This verifier compiles the production `Text.cs` and `SpanMap` source files with trimming and Native AOT analyzers enabled. It translates and runs all 33 `Test*` functions from the upstream Go `spanmap_test.go`, covering nil maps, empty maps, sorted segment storage, exact and approximate virtual mapping, original interval index queries, duplicate groups, feature filtering, tuple JSON round trips, malformed tuples, and validation failures.

Upstream reference: `.reference/TypeScript/tsc/internal/spanmap` (read only). The verifier links production source files directly instead of copying them.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/spanmap/SpanMapVerifier.csproj -c Release -m:1 -nr:false
dotnet run --project eng/verify/spanmap/SpanMapVerifier.csproj -c Release --no-build --no-restore
```

Build outputs are ignored and disposable.
