# Checker Program initialization slice

This directory ports the initial Program-to-Checker handoff from
microsoft/TypeScript v7.1.2 (commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).
The upstream Go sources are the only reference used for the port. Source files
retain Apache-2.0 attribution and modification notices.

`Program` wraps the existing `Compiler.Graph.ProgramGraph` without reloading or
re-resolving files. It preserves processed-file order and canonical/redirect path
identity, binds each production `SourceFile` once through `Binder.BindSourceFile`,
returns sorted and deduplicated binder diagnostics, and caches the checker created
for the Program.

`Checker.NewChecker` establishes the initialization context available in the
current Core slices:

- a process-wide, wrapping 32-bit checker identity;
- the Program, compiler option snapshot, source-file order, and a source-file to
  Program-index map keyed by object identity;
- effective target, module, resolution, decorator, strictness, and variance state;
- transient checker-owned `undefined`, `arguments`, `require`, `unknown`, and
  `globalThis` symbols, with `globalThis` exports pointing at the global table;
- the existing primitive type factory and literal caches;
- global collection from non-external, non-CommonJS script files while preserving
  external-module local isolation and first-in-wins UMD `GlobalExports`;
- the per-checker merged-symbol link store and upstream flag-compatible symbol
  merging, including members/exports, declaration ordering, value-declaration
  precedence, and cross-file duplicate diagnostics;
- deferred ambient modules, global-scope augmentations, undefined redeclaration
  checks, and pattern ambient modules without import attributes;
- special symbol links and core global array/object/function/string/number/
  boolean/RegExp/collection types initialized through `Checker/Globals` at the
  upstream `initializeChecker` position between global augmentations and
  deferred ambient-module merging;
- canonical name-resolution state consumed by `Checker/NameResolution`: compiler
  options, global table, checker-owned special symbols, merged-symbol identity
  storage, and diagnostics are shared without duplicate stores.

This is an initialization slice rather than a full compiler entry. Name lookup
delegates to `Checker/NameResolution`; alias target resolution, external module
augmentations, pattern ambient modules with import attributes, global built-in
type loading beyond the migrated core set, expression checking, and emit remain
owned by later checker slices. Reaching an unported alias or external
augmentation path throws `NotSupportedException` instead of returning fabricated
state. Missing-library diagnostics added during global initialization remain in
the checker-global diagnostic set and are excluded from per-file source
diagnostic queries.
The reused `InitializePrimitiveTypes` slice covers the upstream primitive prefix
through `NonPrimitive`; the later composite string/number/template singletons and
reserved global types advance the upstream type counter and are left for their
owning slices rather than assigning replacement IDs.

Run the independent differential verifier with:

    pwsh eng/verify/run.ps1 -Name checkprogram

The verifier uses its own `CheckProgramVerifier` assembly and an
`InternalsVisibleTo` declaration from this directory. It compares the C# slice
against the pinned upstream Go compiler and checker on multi-file projects.
One fixture also resolves a type alias, an interface, and a `typeof` variable
through the Program-created checker's shared name/type pipeline.
