# TypeScript type-erasure transformer verifier

This offline differential verifier compares
`TypeScriptCS.Transformer.TypeScript.TypeEraserTransformer` with the real Go
`transformers/tstransforms.TypeEraserTransformer` from microsoft/TypeScript
v7.1.2 (`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). It verifies the single
upstream type-erasure pass and its interaction with the shared `NodeFactory`,
`EmitContext`, and `Printer`; it is not a `transpile.TranspileModule` parity
suite.

Each fixture is parsed by both parsers, transformed with the upstream
type-eraser visitor, and compared through a deterministic transformed-node
trace containing kind, byte offsets, node flags, retained-reference identity,
direct original mapping, and the type-node side table attached to variable
names. The 54 fixtures representable by the C# printer are also emitted with
the real Go printer using the same `EmitContext` and compared as complete UTF-8
byte sequences:

- the complete emitted UTF-8 bytes, including names and formatting;
- a deterministic transformed-node trace containing kind, byte offsets, node
  flags, retained-reference identity, direct original mapping, and the type node
  side table attached to variable names.

The current suite contains 54 byte-and-node fixtures and 2 trace-only branch
fixtures. The trace-only cases are JSX opening/self-closing elements whose
remaining JSX output is still rejected by the C# printer; no textual emission
parity is claimed for those two cases. The byte-and-node fixtures include eight
multiline scenarios covering typed modules, generic functions, namespaces and
overloads, mixed imports/exports, runtime enum syntax, ambient declarations,
abstract classes with parameter properties, and comment attachment across
elided declarations. They also cover variables and annotations, type aliases,
interfaces, function overloads, generic calls, assertions, accessors, JSX type
argument erasure, const enums, and JSDoc types. Explicit boundary assertions in
the verifier check that syntax retained for later transforms is not silently
treated as finished JavaScript.

In the covered comment fixture, comments attached to the elided interface are
not emitted, while the JSDoc attached to the surviving function remains; both
cases are compared with real Go bytes.

## Standalone type-erasure boundary

`TypeEraserTransformer` ports only the upstream `TypeEraserTransformer` stage.
After this pass, code containing only erasable TypeScript syntax can be printed
as valid JavaScript: variable and parameter annotations, type aliases,
interfaces, type parameters and arguments, `as`/angle-bracket/non-null/
`satisfies` assertions, ambient declaration elision, overload elision,
`implements` clauses, type-only class fields, and explicit type-only import or
export clauses and specifiers.

Other TypeScript runtime syntax is intentionally preserved for later compiler
stages. The verifier asserts these boundaries against real Go output:

- non-const and const `enum` declarations remain, including the `const` modifier
  when `PreserveConstEnums` is not enabled;
- instantiated `namespace` and module declarations remain;
- constructor parameter-property modifiers such as `private readonly` remain
  for the runtime-syntax transform;
- decorators remain for the legacy-decorator transform, including upstream's
  special handling for decorated `abstract` and `declare` fields;
- JSX tags remain for the JSX transform;
- import/export declarations remain structurally present, and unused value
  imports are not removed because value-aware import elision is a separate
  resolver-backed pass.

The real Go compiler emitter runs these stages in order: optional decorator
metadata, type erasure, optional import elision, runtime syntax (`enum`,
`namespace`, parameter properties), optional legacy decorators, optional JSX,
ES downlevel transforms, `use strict`, module-format transformation, and
optional const-enum inlining. `transpile.TranspileModule` drives that complete
compiler emit pipeline for one file and returns final JavaScript plus optional
source maps and diagnostics. This verifier does not run the import-elision,
runtime-syntax, decorator, JSX, downlevel, module-format, `use strict`,
const-enum-inlining, source-map, or declaration-emit stages, and it performs no
type checking or diagnostic comparison.

Known gaps remain explicit: JSX byte emission is not yet covered because the
C# printer rejects JSX expression kinds, the CommonJS-reparsed
`JSImportDeclaration` branch and grammar-error-only `in`/`out` variance token
branch are ported but have no dedicated fixture, and final JavaScript parity
with `transpile.TranspileModule` requires a separate chained-transform
verifier.

Run the verifier through the repository runner:

```powershell
eng/verify/run.ps1 -Name tsstrip -Configuration Release
```
