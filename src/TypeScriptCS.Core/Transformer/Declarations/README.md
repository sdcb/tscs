<!--
  Source: microsoft/TypeScript v7.1.2
  (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
  .reference/TypeScript/tsc/internal/transformers/declarations and
  .reference/TypeScript/tsc/internal/printer/emitresolver.go.
  Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
  Apache-2.0 modifications: documents the explicit-annotation declaration-emit slice.
-->

# Declaration transformer

This directory ports the first checker-independent slice of
`internal/transformers/declarations`. `DeclarationTransformer` follows the upstream
source-file and statement visitor order, late visibility replacement map, modifier
masking, ambient/default declaration shaping, interface member transforms, parameter
and type-parameter handling, and type-node subtree dispatch. It reuses the shared
`Transformer` visitor, `EmitContext`, `NodeFactory`, `Printer`, and original-node
identity rules in `TypeScriptCS.Core`.

The implemented slice covers explicitly annotated or ambient declarations:

- variable statements and declarations with explicit type annotations;
- function declarations with explicit parameter and return annotations, including
  overload signatures, default-parameter optionality, `this` parameters, rest
  parameters, and type predicates;
- interfaces with type parameters, heritage clauses, property/method/call/construct/
  index signatures, and accessor members;
- type aliases, including unions, intersections, conditional/infer types, mapped
  types, type literals, function/constructor types, and import types;
- JSDoc-style leading comments and non-ASCII identifiers/comments through preserved
  UTF-8 byte ranges.

`IDeclarationEmitHost` supplies output paths, case sensitivity, and reference lookup.
`IDeclarationEmitResolver` supplies the upstream `printer.EmitResolver` queries used by
this slice. A production resolver must perform checker visibility and overload checks;
the verifier provides a bounded binder-backed adapter for local top-level declarations.

## Explicit inference boundary

Checker-backed type serialization is not yet available in Core. Before setting
`IDeclarationEmitResolver.SupportsTypeInference`, `EnsureType`, `EnsureNoInitializer`,
and `EnsureTypeParams` check that capability and throw `NotSupportedException`. Missing
variable/parameter/return annotations therefore never become a fabricated `any` node.
The following options or syntax also fail explicitly instead of taking a partial path:

- `isolatedDeclarations`, `stripInternal`, and `rewriteRelativeImportExtensions`;
- top-level classes, enums, namespaces/modules, imports, export declarations, export
  assignments, and CommonJS declaration synthesis;
- binding-pattern initializers that require declaration type inference;
- JavaScript declaration emit and accessible-symbol diagnostics.

The current work is intentionally a transform/printer slice. Wiring it into
`Compiler.Emit.EmitterDriver` and the public `Program.Emit` facade belongs to a later
integration change. The dedicated verifier is `eng/verify/declarationemit` with
assembly name `DeclarationEmitVerifier`.
