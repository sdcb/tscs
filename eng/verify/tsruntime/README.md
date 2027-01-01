# TypeScript enum runtime-syntax verifier

This offline differential verifier compares
TypeScriptCS.Transformer.RuntimeTypeScript.EnumRuntimeSyntaxTransformer with
the real Go RuntimeSyntaxTransformer enum and const-enum path from
microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7).

The Go oracle parses each fixture, binds it, creates a real checker.EmitResolver,
records checker-owned enum member values and identifier export containers, then
runs the real TypeEraserTransformer, RuntimeSyntaxTransformer, and Printer with
one shared EmitContext. The C# side runs the existing C# TypeEraserTransformer
and the new EnumRuntimeSyntaxTransformer with a shared NodeFactory and
EmitContext, using only the checker data supplied by the Go oracle.

For every fixture, the verifier compares:

- the complete emitted UTF-8 byte sequence;
- a transformed-node trace containing kind, UTF-8 byte offsets, node flags,
  retained original identity, direct original-kind mapping, comment range,
  source-map range, and EmitFlags.

The 18 fixtures cover auto-incremented and explicit numeric members, negative
values, bitwise and arithmetic constant expressions, Infinity, negative
infinity, NaN, floating-point formatting, string enums, enum-member references
inside initializers, merged declarations, block-scoped enums, exported enums,
literal and Unicode member names, const enums with default erasure,
PreserveConstEnums, IsolatedModules, ambient enum elision after type erasure,
comment placement, and System-module leading-comment rules.

## Checker dependency

The upstream transformer calls EmitResolver.GetEnumMemberValue for every enum
member and calls ReferenceResolver.GetReferencedExportContainer for identifier
references inside an enum. This slice does not evaluate constants or infer
identifier bindings. IRuntimeSyntaxResolver is the required checker boundary.

For verification, the Go oracle reports real checker results as IEEE-754 bits,
strings, IsSyntacticallyString, and the container span for each resolved
identifier. The C# verifier reconstructs those values for
OracleRuntimeSyntaxResolver. Transforming an enum without a resolver throws an
explicit InvalidOperationException. The C# checker does not yet implement
GetEnumMemberValue or the referenced-export-container query, so production use
must wait for or inject those checker services.

## Implemented enum behavior

- Emits the leading var declaration only for the first merged declaration of a
  name in the current scope; block scopes use let.
- Emits the immediately invoked function expression and member assignments,
  including explicit numeric reverse mappings and string-value omission.
- Uses checker values for constant folding and never derives incremental or
  computed values locally.
- Preserves non-const enums, configurable const-enum emission through
  PreserveConstEnums and IsolatedModules, export modifiers, comment ranges,
  source-map ranges, and System-module leading-comment suppression.
- Rewrites enum-member identifier references to qualified member accesses while
  visiting enum declarations.

## Explicit gaps and standalone boundaries

- Namespace/module runtime lowering is not implemented. An enum inside a
  namespace or module throws NotSupportedException rather than emitting an
  incorrect declaration.
- Generated names are materialized for enum nodes only. In upstream,
  NewGeneratedNameForNode on an enum resolves to the enum declaration name
  because an enum is not a locals container. C# EmitContext does not yet carry
  AutoGenerateInfo or the general Printer name generator, so this slice creates
  synthesized identifiers with that resolved name and tracks them locally.
- Parameter properties, class/constructor rewrites, import/export lowering,
  function and variable hoisting rewrites, and other RuntimeSyntaxTransformer
  paths are not part of this module.
- Const-enum reference inlining is a separate upstream transform
  (inliners.ConstEnumInliningTransformer). When a const enum is erased here,
  references such as Hidden.A remain for that later stage.
- Source-map generation, declaration emit, syntax diagnostics, and full
  transpile.TranspileModule output are not verified.
- Two explicit negative boundary checks confirm the current fail-fast behavior:
  namespace-contained enums and enums without a checker resolver must throw.

Run the verifier through the repository runner:

    eng/verify/run.ps1 -Name tsruntime -Configuration Release
