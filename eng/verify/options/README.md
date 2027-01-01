# Options verifier

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This Release verifier references the real `TypeScriptCS.Core` project and checks
the generated `TsOptions` metadata against upstream Go declarations and
diagnostics. It requires no test framework, probe stubs, or Go toolchain.

It verifies:

- all 287 diagnostic occurrences map in order to the expected 156 real
  `DiagnosticMessages` `Message` objects;
- those objects are the canonical instances from `DiagnosticMessages.AllMessages`
  and their code, category, key, and text match the pinned upstream Go source;
- the duplicate `OptionDiagnosticMessages` table and staging message type are gone;
- all seven referenced Core enums, including `Tristate`, are reused directly with
  matching ordered keys, numeric values, and `TSUnknown` option defaults;
- declaration counts, order, shared object identity, name maps, library lookup,
  and `TargetToLibMap` behavior remain intact;
- the generated `CompilerOptions` slice contains all 117 path-independent fields
  with upstream defaults, and effective target/module/resolution/detection,
  strictness, declarations, JSON, JSX, class-field, newline, and module-kind
  algorithms match the upstream Go branch behavior.

From the repository root:

```powershell
dotnet build TypeScriptCS.slnx -c Release -m:1 -nr:false
dotnet build eng/verify/options/OptionsVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/options/bin/Release/net11.0/TypeScriptCS.OptionsVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --repo .
```
