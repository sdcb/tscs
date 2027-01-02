# CheckImportsVerifier

Apache-2.0 modifications: standalone differential verifier for
`Checker/ModuleChecking`. It writes multi-file TypeScript fixtures, runs the
real C# `Program`-bound checker slice, and compares normalized diagnostics with
the pinned Go `checkImportDeclaration` implementation through a temporary
offline overlay. It also verifies explicit `NotSupportedException` boundaries
for imported emit-helper validation, source-phase import resolution, and nested
illegal imports outside ProgramGraph top-level edges. Module-format behavior,
including Node16 inference, is compared through the shared grammar helper.
