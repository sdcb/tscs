<!--
  Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
  .reference/TypeScript/tsc/internal/compiler/emitter.go and
  .reference/TypeScript/tsc/internal/transformers/tstransforms/runtimesyntax.go.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: documents the runtime emit stage and its checker-backed boundary.
-->

# Runtime emit stage

This directory connects the ported Go runtime-syntax transformer to the ESNext
compiler emit path. Upstream `getScriptTransformers` places
`NewRuntimeSyntaxTransformer` after type erasure and import elision, before
use-strict, module emit, and const-enum inlining. The stage in this directory has
the same position and shares the emitter's `EmitContext`.

`RuntimeEmitSupport.Analyze` scans a parsed or type-erased source file and
returns whether runtime lowering is unnecessary, supported, or blocked. It
recognizes emitted enums, instantiated namespaces, constructor parameter
properties, and internal `import =` aliases. Ambient and non-instantiated
declarations are treated as elided by the preceding type-eraser stage. Known
unsupported shapes fail explicitly, including exported binding-pattern variables
inside namespaces, anonymous decorated classes, and invalid generated-name
containers.

`RuntimeEmitStage.TransformSourceFile` runs `EnumRuntimeSyntaxTransformer`
with a `CheckerEnumResolver` built from the real bound checker. Enum values and
identifier export containers are therefore resolved through the existing
`Checker` enum evaluation and reference-resolution slices rather than inferred
locally. When support analysis reports `NotRequired`, the stage returns the
source file unchanged.

`RuntimeEmitChecker` builds a minimal `Checker.Program` view over the exact
source-file nodes already parsed by `InMemoryEmitHost`; it avoids reparsing so
the emitter's original-node mappings and the checker's node links share
identity. `EmitHost.GetCheckerEnumResolver` exposes the lazily created adapter
to `EmitterDriver`.

`SupportedSubset.ValidateSourceFile` invokes `RuntimeEmitSupport.Analyze` when
`verbatimModuleSyntax` is enabled and rejects blocked shapes before any output
is written. `Emitter.RunScriptTransformers` then runs `RuntimeEmitStage` after
`TypeEraserTransformer` and before `JSXTransformer`, matching Go transformer
order. Without `verbatimModuleSyntax`, runtime syntax remains on the explicit
unsupported boundary.

The supported integration scenario is `Target = ESNext`, `Module = ESNext`, and
`VerbatimModuleSyntax = true`. TSX sources are accepted when the existing JSX
stage is enabled; runtime lowering runs before JSX. Options and stages outside
the runtime transform remain the caller's responsibility; in particular,
decorators, downlevel transforms, import elision without verbatim module syntax,
and declaration emit are validated by their owning compiler slices.

Run the dedicated byte-level verifier from the repository root:

```powershell
pwsh ./eng/verify/run.ps1 runtimeemit -Upstream .reference/TypeScript/tsc/internal
```

The verifier builds the real single-file program, binds it through the
production checker, runs type erasure, this runtime stage, use-strict, ESNext
module syntax, and the production printer, and compares the UTF-8 result byte
for byte with the pinned Go `Program.Emit`. With `--vue-root` and `--hono-root`
it additionally checks the 43 locked-corpus files that previously blocked on
enum, namespace, or parameter-property runtime syntax.
