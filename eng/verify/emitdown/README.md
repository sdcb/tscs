<!--
  Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
  Apache-2.0 modifications: documents the protected EmitDown verifier.
-->
# EmitDown verification

`EmitDownVerifier` runs the real TypeScriptCS parse, type-erasure, guarded expression downlevel,
use-strict, ES module, and printer pipeline in memory. It compares the resulting UTF-8 bytes with
the pinned Go compiler's real `Program.Emit` output.

The byte differentials cover target selection and ordering:

- ES2019 lowers logical assignment, then nullish coalescing, then optional chaining.
- ES2020 lowers logical assignment only and preserves native `??` and `?.`, including expressions
  whose bases would require temporary variables if those transforms ran.
- ES2021 and newer preserve all three expression forms and return the source by identity.
- Combined expressions cover `??=` interacting with `??`, `?.`, and logical operators, typed
  declarations, script and external-module output, and non-ASCII UTF-8 identifiers and literals.

The verifier separately confirms the explicit guard boundaries. For temporary-variable cases it
checks that Go `Program.Emit` really allocates `_a`, while TypeScriptCS rejects the case before
transforming because `Transformer/ES` does not yet port printer `NewTempVariable`. It also checks
explicit failures for targets below ES2019, JSON, and syntax requiring missing class-fields,
decorator, using, runtime-syntax, or parameter-property stages.

Run it from the repository root with the offline Go 1.27.4 toolchain:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/emitdown/EmitDownVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/emitdown/bin/Release/net11.0/EmitDownVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal
```

The unified runner also discovers `emitdown` through `verify.json`:

```powershell
pwsh eng/verify/run.ps1 -Name emitdown -UpstreamRoot ../upstream/tsc/internal
```
