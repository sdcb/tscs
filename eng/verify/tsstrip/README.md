# TypeScript type-erasure transformer verifier

This offline differential verifier compares
`TypeScriptCS.Transformer.TypeScript.TypeEraserTransformer` with the real Go
`transformers/tstransforms.TypeEraserTransformer` from microsoft/TypeScript
v7.1.2 (`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

Each fixture is parsed by both parsers, transformed with the upstream
type-eraser visitor, and compared through a deterministic transformed-node
trace containing kind, byte offsets, node flags, retained-reference identity,
direct original mapping, and the type-node side table attached to variable
names. Fixtures representable by the current C# printer are also emitted with
the real printer using the same `EmitContext` and compared as complete UTF-8
byte sequences:

- the complete emitted JavaScript bytes, including UTF-8 names and formatting;
- a deterministic transformed-node trace containing kind, byte offsets, node
  flags, retained-reference identity, direct original mapping, and the type node
  side table attached to variable names.

The first complete slice covers 35 byte-and-node fixtures and 13 trace-only
branch fixtures. It exercises variables and annotations, type aliases,
interfaces, ambient declarations, function overloads, generic calls and
instantiations, type assertions and `as`/`satisfies`/non-null expressions,
parenthesized assertions, class members and heritage clauses, accessors,
parameter properties, leaf-level runtime identity, instantiated and elided
namespaces, import/export erasure, const enums, JSX type arguments, and JSDoc
types. Trace-only fixtures cover branches whose remaining output nodes are
outside the current C# printer slice; they do not claim textual emission parity
for those unsupported printer constructs.

Run the verifier through the repository runner:

```powershell
eng/verify/run.ps1 -Name tsstrip -Configuration Release
```
