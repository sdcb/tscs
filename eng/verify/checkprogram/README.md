# Checker Program verification

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(715a8bf8d11b6ffac48be74167ea8caefa09e7a7).

`CheckProgramVerifier` is the independent acceptance project for the
`Checker/Program` initialization slice. Its unique assembly name is declared in
the project and `verify.json`, and the slice grants access only to that assembly
through `InternalsVisibleTo`.

The verifier creates real multi-file TypeScript projects and compares the C#
Program and Checker state against the read-only upstream Go compiler and checker.
The Go side uses a temporary overlay hook in the pinned `checker` package and
constructs its Program through the real `compiler.NewProgram` path. No upstream
files are modified.

The differential cases cover:

- initial unbound state, Program binding, and sorted binder diagnostics;
- Program source-file order, path identity, and cached checker identity;
- wrapping checker IDs, option snapshots, file-index maps, primitive type IDs,
  and per-checker cache isolation;
- cross-file merging of variables, overloads, interfaces, namespaces, enums,
  and value declarations;
- external-module and CommonJS local isolation, including matching local names;
- UMD `GlobalExports` first-in-wins collection;
- duplicate and block-scoped redeclaration diagnostics with related information;
- deferred ambient modules, simple pattern ambient modules, `globalThis` and
  `undefined` redeclaration diagnostics, and type-only `undefined` exceptions.
- real Program-checker name and type resolution for a type alias, interface,
  `typeof` variable reference, link caches, and clean diagnostics.

Run from the repository root with the cached offline Go 1.27.4 toolchain:

    pwsh eng/verify/run.ps1 -Name checkprogram
