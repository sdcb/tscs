# CheckModuleDeclVerifier

Apache-2.0 modifications: standalone differential verifier for
`Checker/ModuleDeclarations`. It writes multi-file TypeScript fixtures, loads
them through the real `ProgramGraphLoader` and `Checker`, invokes
`CheckModuleDeclarations` on every program source file, and compares normalized
diagnostics with the pinned Go `checkModuleDeclaration` implementation through a
temporary offline overlay.

The comparison covers diagnostic order, code, category, UTF-8 byte position and
length, message key and arguments, and related-information ranges. It also
checks module instantiation state, merged symbol flags and declaration counts,
and the `GetTypeOfModuleImportAttributes` cache result and type identity.
Fixtures cover namespaces, dotted and nested namespaces, illegal declaration
contexts, ambient and relative module names, global and external module
augmentations, erasable and isolated module options, verbatim CommonJS export
modifiers, class/function namespace merge ordering, commonjs reserved-name
collisions, import-attributes grammar and assignability, and UTF-8 offsets.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkmoduledecl -Upstream .reference/TypeScript/tsc/internal
```

The verifier uses the unique assembly name `CheckModuleDeclVerifier`, reads the
upstream Go tree only through a temporary overlay, and never writes into it.
