# FileInclude verifier

Standalone verifier for `src/TypeScriptCS.Core/Compiler/FileInclude`. It builds
the real Core project through a project reference and accesses internal APIs
through the module's exact `FileIncludeVerifier` friend assembly declaration.

The verifier checks the C# include-reason model, accessor and identity
semantics, UTF-8 source slicing, diagnostic placement, all four referenced-file
diagnostic branches, related information, and the redirect/cache records. It
also runs a small standalone Go oracle against the read-only upstream compiler
to compare `ExplainFiles` output and a missing type-reference diagnostic.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name fileinclude -UpstreamRoot <path-to-tsc-or-internal>
```
