# Diagnostics generator

Apache-2.0 modifications. Ported from microsoft/TypeScript v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), `internal/diagnostics/generate.go`.

This generator reads the Go `diagnostics_generated.go` table and emits
`src/TypeScriptCS.Core/Diagnostics/DiagnosticMessages.Generated.cs`. It preserves
upstream code order, diagnostic codes, categories, keys, English text, and the
`reportsUnnecessary`, `elidedInCompatibilityPyramid`, and `reportsDeprecated`
flags. Generated Go names are converted to C# PascalCase by splitting on `_` and
capitalizing each segment without changing the remaining casing, so initialisms
such as `JS`, `TS`, and `JSX` are retained.

The generator rejects incomplete or reordered input. It validates the complete
2,247-entry inventory, category counts (0 warning, 1,419 error, 20 suggestion,
808 message), exact flag inventories (9 unnecessary, 4 compatibility pyramid,
2 deprecated), 211 `X_`-prefixed Go names, 307 keys truncated to 100 base bytes, unique
codes/keys/member names, exact `allMessages` order, and representative naming,
key truncation, numeric-key, punctuation, flag, first, and last entries.

Build and run from the repository root:

```powershell
dotnet build generators/Diagnostics/TypeScriptCS.Generators.Diagnostics.csproj -m:1 -nr:false
dotnet generators/Diagnostics/bin/Debug/net11.0/TypeScriptCS.Generators.Diagnostics.dll `
  --input .reference/TypeScript/tsc/internal/diagnostics/diagnostics_generated.go `
  --generated-json .reference/TypeScript/tsc/internal/diagnostics/diagnosticMessages.generated.json `
  --output src/TypeScriptCS.Core/Diagnostics/DiagnosticMessages.Generated.cs
```

Use `--check` instead of writing to verify an existing generated file. The
`--generated-json` option is optional and cross-checks key order and English
texts against upstream `diagnosticMessages.generated.json`.
