# Checker flags generator

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`) for the TypeScriptCS port.

This standalone .NET 11 console generator reads the pinned Go sources from
`internal/checker`, extracts every checker-owned numeric type with a constant
block, and emits the corresponding C# enums in namespace `TypeScriptCS.Checker`.
It excludes the `TypeId` and `SignatureId` scalar ID aliases and does not copy
Ast-owned flags such as `CheckFlags` or `SymbolFlags`.

The generator preserves declaration and member order, enum visibility, explicit
underlying widths, composite flag expressions, and value aliases. Generated
members omit the Go constant prefix. Go `int` maps to C# `int` following the
repository convention; `byte`/`uint8`, `int8`, `int32`, `uint32`, and `uint64`
map to `byte`, `sbyte`, `int`, `uint`, and `ulong` respectively.

## Reproduce

Run from the repository root:

```powershell
dotnet build generators/CheckerFlags/CheckerFlags.csproj -c Release -m:1 -nr:false
dotnet run --project generators/CheckerFlags/CheckerFlags.csproj -c Release --no-build -- `
  --source .reference/TypeScript/tsc/internal/checker `
  --output src/TypeScriptCS.Core/Checker/Flags `
  --inventory eng/verify/checkerflags/FlagInventory.g.cs
dotnet run --project generators/CheckerFlags/CheckerFlags.csproj -c Release --no-build -- `
  --source .reference/TypeScript/tsc/internal/checker `
  --output src/TypeScriptCS.Core/Checker/Flags `
  --inventory eng/verify/checkerflags/FlagInventory.g.cs `
  --check
```

The `--check` mode regenerates every file in memory and fails when any enum
file is missing, stale, or unexpected, or when the verifier inventory differs.
All generated files use deterministic UTF-8 without a BOM and LF line endings.
