# Checker/ExportChecking

Apache-2.0 modifications: this slice ports the Go export-checking paths
`checkExportDeclaration`, `checkExportSpecifier`, `checkExportAssignment`, and
`checkExternalModuleExports` together with their export-specific grammar,
import-attribute, isolated-module, verbatim-module-syntax, and alias-reference
helpers. It reuses the shared Program-bound `Checker`, `AliasResolution`,
`NameResolution`, relation diagnostics, and link stores without creating parallel
symbol tables or module resolution state.

The verifier runs the same multi-file projects through the real Program in C# and the
pinned Go source and compares diagnostics (including UTF-8 byte positions, message
arguments, and related information), symbol/alias-reference state, import-attribute
type caches, and module export-check state.

The entry points are ready for `Checker/SourceChecking` to dispatch export
declarations and assignments. Two implementation boundaries fail explicitly with
`NotSupportedException`: external emit-helper checking under `importHelpers`
(which depends on the unported helpers-module/signature slice), and recovering
package-json-sensitive implied formats for generic filenames under Node16-family
module modes because `Program` does not yet expose source-file metadata.

Import attributes reuse the real shared relation for a declared global
`ImportAttributes` type. The current relation slice does not yet compare anonymous
object literals with interface members, so the differential fixtures exercise the
missing-global diagnostic, attribute grammar, resolution-mode checks, and
object-literal type cache while that relation dependency remains outside this slice.

Run the slice verifier from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkexports -Upstream .reference/TypeScript/tsc/internal
```

The verifier assembly is `CheckExportsVerifier`.
