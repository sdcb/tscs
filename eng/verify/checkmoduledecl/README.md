# CheckModuleDeclVerifier

Apache-2.0 modifications: standalone differential verifier for
`Checker/ModuleDeclarations`. It writes multi-file TypeScript fixtures, loads
them through the real `ProgramGraphLoader` and `Checker`, checks every program
source file through the real `Checker.GetDiagnostics` source-checking entry,
and compares normalized diagnostics with the pinned Go checker through a
temporary offline overlay. The positive path includes module bodies, nested and
dotted namespace declarations, ambient modules, augmentations, and
import-attribute type literals dispatched through `Checker/SourceChecking`.

The comparison covers diagnostic order, code, category, UTF-8 byte position and
length, message key and arguments, and related-information ranges. It also
checks module instantiation state, merged symbol flags and declaration counts,
and the `GetTypeOfModuleImportAttributes` cache result and type identity.
Fixtures cover namespaces, dotted and nested namespaces, illegal declaration
contexts, ambient and relative module names, global and external module
augmentations, erasable and isolated module options, verbatim CommonJS export
modifiers, merged namespace declarations, commonjs reserved-name collisions,
import-attributes grammar and assignability, and UTF-8 offsets.

The positive path uses `Checker.GetDiagnostics` on each Program source file and
therefore exercises the same `Checker/SourceChecking` dispatch as production.
Two explicit C#-only checks cover the remaining import-equals/module-body
statement boundary and the existing structured import-attributes relation
diagnostic boundary. Namespace merging with a class or function remains outside
the positive differential until `Checker/ClassChecking` and `Checker/Functions`
support those merged declarations.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkmoduledecl -Upstream .reference/TypeScript/tsc/internal
```

The verifier uses the unique assembly name `CheckModuleDeclVerifier`, reads the
upstream Go tree only through a temporary overlay, and never writes into it.
