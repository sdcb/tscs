# Diagnostics verification

Apache-2.0 modifications. Ported from microsoft/TypeScript v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), `internal/diagnostics/diagnostics.go`
and `diagnostics_test.go`.

This self-contained `net11.0` program links only
`src/TypeScriptCS.Core/Diagnostics/*.cs` and verifies English diagnostic formatting,
Go-style argument conversion, placeholder parsing, invalid UTF-16 replacement,
message localization fallbacks, key lookup, and all 2,247 generated messages.

Build and run from the repository root:

```powershell
dotnet build eng/verify/diagnostics/TypeScriptCS.Diagnostics.Verify.csproj -m:1 -nr:false
dotnet eng/verify/diagnostics/bin/Debug/net11.0/TypeScriptCS.Diagnostics.Verify.dll
```

The non-string argument cases cover Go `%v` behavior for booleans, sized integers,
native integers, runes, floating-point boundaries, infinities, NaN, negative zero,
diagnostic categories, keys, messages, exceptions, slices, and sorted maps. Localized
non-English payload tables are outside this English-formatting slice.
