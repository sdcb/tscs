# Options metadata generator

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), for the TypeScriptCS port.

This standalone .NET 11 console generator reads the pinned Go sources under the
upstream `internal/` tree and emits the `TsOptions` metadata slice. Generated
declarations reference the mainline Core enums and the real
`TypeScriptCS.Diagnostics.DiagnosticMessages` table. The generator has no NuGet
dependencies and does not invoke TypeScript, Node, Python, or the Go toolchain.

## Reproduce

From the repository root:

```powershell
dotnet build generators/Options/OptionsGenerator.csproj -c Release -m:1 -nr:false
dotnet run --project generators/Options/OptionsGenerator.csproj -c Release --no-build -- `
  --upstream .reference/TypeScript/tsc/internal `
  --diagnostics src/TypeScriptCS.Core/Diagnostics/DiagnosticMessages.Generated.cs `
  --output src/TypeScriptCS.Core/TsOptions
dotnet run --project generators/Options/OptionsGenerator.csproj -c Release --no-build -- `
  --upstream .reference/TypeScript/tsc/internal `
  --diagnostics src/TypeScriptCS.Core/Diagnostics/DiagnosticMessages.Generated.cs `
  --output src/TypeScriptCS.Core/TsOptions --check
```

`--check` regenerates in memory and exits nonzero when any output is missing or
differs from the checked-in file. Output always uses deterministic UTF-8 without
a BOM and LF line endings.

## Extracted inputs

The generator pins normalized LF SHA-256 hashes for these files before parsing:

- `internal/tsoptions/declarations_generated.go`
- `internal/diagnostics/diagnostics_generated.go`
- `internal/core/options_generated.go`
- `internal/core/tristate.go`

The first file supplies every declaration, ordered enum map, deprecated set, and
default-library map. The second validates that every referenced upstream
diagnostic symbol exists; its values are not copied. The last two supply the
numeric values and underlying widths for the Core enum symbols referenced by
those declarations. Any upstream drift fails loudly until reviewed deliberately.

`--diagnostics` points to the mainline generated diagnostics source. The
generator verifies that every referenced diagnostic owns a matching
`DiagnosticMessages` member before emitting direct references to those real
`Message` instances.

The generator implements a small parser for the Go composite-literal subset used
by the generated declarations file. It rejects unknown top-level variables,
option fields, expression shapes, diagnostics, and Core enum symbols instead of
silently dropping data.

## Outputs and semantics

- `OptionDeclarations.g.cs` contains the shared option instances, declaration and
  build slices, element map, compiler/type-acquisition/root declarations, and name
  maps. Array and field order match upstream. Repeated references share objects:
  `OptionsDeclarations`, `BuildOpts`, element maps, and root maps point at the same
  option instances as upstream. Diagnostic fields reference the canonical
  `DiagnosticMessages` static `Message` objects directly, preserving reference
  identity as well as code, category, key, and text.
- `OptionEnumMaps.g.cs` contains ordered enum maps, `Libs`, `LibFilesSet`, the
  deprecated-key map, and `TargetToLibMap`. `ScriptTarget`, `ModuleKind`,
  `ModuleResolutionKind`, `ModuleDetectionKind`, `JsxEmit`, and `NewLineKind`
  values reference the real enums in `TypeScriptCS.Core`. Only values of pending
  Core enum types use the width-preserving `OptionEnumValue` descriptor.

## Current slice boundary

Mainline Core currently provides the six reused option enums above but not yet
`Tristate`; the six `core.TSUnknown` defaults therefore use `OptionEnumValue` as a
generic symbolic descriptor until that type lands. No duplicate Core enum or
diagnostic message types are generated in `TsOptions`.

Deferred until their independently owned inputs exist:

- `src/TypeScriptCS.Core/CompilerOptions.cs` (`Tristate`, path
  wrappers, ordered paths map, and plugin import type)
- `PathValueAsString` and `PathValuesAsStrings` (`tspath` wrapper types)
- `GetDefaultLibFileName` (consumes `CompilerOptions.GetEmitScriptTarget()`)
- `CommandLineOptionNameMap.GetSpellingSuggestion` (Core spelling-suggestion
  algorithm)
- command-line/tsconfig parsing, validation, serialization, and diagnostic
  formatting
