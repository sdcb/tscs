# Module verification

This verifier references the real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj`
project and compares the migrated `TypeScriptCS.Module` slice with the read-only
upstream Go module package from `microsoft/TypeScript` v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

The C# slice covers the contracts and algorithms that depend only on packages
already present in Core:

- `ResolutionHost`, `Resolver`, `ResolvedProjectReference`, `ResolutionData`,
  `ModeAwareCacheKey`, and `ModeAwareCache<T>`;
- `NodeResolutionFeatures`, `PackageId`, `ResolvedModule`,
  `ResolvedTypeReferenceDirective`, `Extensions`, `DiagAndArgs`, and `Tracer`;
- module package helpers for node package roots, scoped package names,
  pattern-key ordering, resolution diagnostics, and emitted JavaScript
  extensions;
- resolution modes and conditions, node feature masks, redirected compiler
  options, path-pattern parsing/matching, and pattern trailers;
- resolution candidates, CommonJS directory-intent normalization, extension
  splitting, and dynamic-path candidate construction;
- `StaticResolutionEntry`, `StaticResolutions`, and `StaticResolver` lookup
  precedence, fallback behavior, validation, and error formatting.

The oracle directly imports the upstream `internal/module` package for exported
functions. It also extracts the exact unexported candidate and helper functions
from the read-only upstream `types.go` and `resolver.go` into
`obj/oracle-run/extracted.go` for differential checks. The upstream directory is
never modified. The oracle copies the upstream `go.sum` to the generated run
directory and uses only the locally cached Go 1.27.4 toolchain with
`GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false
dotnet build eng/verify/module/Module.Verify.csproj -c Release -m:1 -nr:false
dotnet eng/verify/module/bin/Release/net11.0/Module.Verify.dll --upstream .reference/TypeScript/tsc
```

The repository verification runner discovers this project automatically:

```powershell
pwsh eng/verify/run.ps1 -Name module -UpstreamRoot .reference/TypeScript/tsc
```

The following upstream pieces depend on packages not yet migrated to Core and
remain for later resolver slices: `packagejson` loading and caching,
`contentmapper`, `semver` versioned-types ranges, `DefaultResolver`,
`ResolutionData` cloning and package-json cache forwarding,
`GetAutomaticTypeDirectiveNames`, and entrypoint export-map algorithms.
