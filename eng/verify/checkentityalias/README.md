# CheckEntityAliasVerifier

Apache-2.0 modifications: this verifier exercises the entity-name resolution
slice in `Checker/Symbols/Checker.Symbols.Names.cs` against the pinned
TypeScript v7.1.2 Go checker.

The shared multi-file fixture covers named imports, default imports, namespace
imports, local and chained re-exports, `export *`, type-only aliases, qualified
type names and property accesses. It compares resolved symbol identity, flags,
parents, declarations, type-only markers, diagnostics, UTF-8 byte ranges,
declared type references, unresolved-symbol interning, missing aliases and
circular aliases with the real Go `resolveEntityName`,
`resolveTypeReferenceName`, alias resolver and type-reference path.
It also compares alias value types through `GetTypeOfSymbol`, covering value,
namespace, re-exported, type-only, default, missing and circular aliases, the
error-type fallback, and cached value-link identity.

Run it from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkentityalias -Upstream .reference/TypeScript/tsc/internal
```

The verifier assembly is `CheckEntityAliasVerifier`.
