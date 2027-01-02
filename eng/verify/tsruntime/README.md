# TypeScript runtime-syntax verifier

This offline differential verifier compares
TypeScriptCS.Transformer.RuntimeTypeScript.EnumRuntimeSyntaxTransformer with
the real Go RuntimeSyntaxTransformer from microsoft/TypeScript v7.1.2
(715a8bf8d11b6ffac48be74167ea8caefa09e7a7). The verified slice covers enum and
const-enum lowering, namespace/module closures, exported and local declarations,
nested and dotted paths, merged declarations, and namespace import aliases.

The Go oracle parses each fixture, binds it, creates a real checker.EmitResolver,
records checker-owned enum member values and identifier export containers, then
runs the real TypeEraserTransformer, RuntimeSyntaxTransformer, and Printer with
one shared EmitContext. The C# side binds the parsed file with the C# Binder,
runs the existing C# TypeEraserTransformer and EnumRuntimeSyntaxTransformer with
a shared NodeFactory and EmitContext, and consumes the checker data supplied by
the Go oracle.

For every fixture, the verifier compares:

- the complete emitted UTF-8 byte sequence;
- a transformed-node trace containing kind, UTF-8 byte offsets, node flags,
  retained original identity, direct original-kind mapping, comment range,
  source-map range, and EmitFlags.

The 35 fixtures cover enum/const-enum behavior and namespace/module behavior:

- numeric auto-increment, explicit numeric values, negative values, bitwise and
  arithmetic constant expressions, Infinity, negative infinity, NaN, numeric
  formatting, string enums, enum-member references, merged enums, block-scoped
  enums, exported enums, literal and Unicode member names;
- const-enum default erasure, PreserveConstEnums, IsolatedModules, ambient enum
  elision after type erasure, comment placement, and System-module comments;
- namespace-local and exported variables, functions, classes, enums, and
  namespaces; comma-inlined exported variable assignments; declarations with no
  initializer; merged namespace declarations; explicit nested namespaces;
  dotted paths; merged nested namespaces; module declarations; async exported
  functions; derived class exports;
- ES import/export elision inside namespaces, internal qualified import-equals
  aliases, exported import aliases, non-exported nested namespaces, local
  destructuring, type-only namespace erasure, and namespace comment ranges.

## Actual dependencies

The transformer extends the shared Transformer and uses the real NodeFactory,
NodeVisitor, EmitContext, ModifierVisitor.ExtractModifiers, and VisitorEnvironment
environment operations StartVariableEnvironment and
EndAndMergeVariableEnvironment. TypeEraserTransformer normally runs before the
runtime pass in both the oracle and verifier.

IRuntimeSyntaxResolver is the checker dependency boundary:

- GetEnumMemberValue supplies the parsed-member result consumed by enum
  lowering. The value is jsnum.Number or string plus IsSyntacticallyString.
- GetReferencedExportContainer supplies the enum or module declaration that owns
  an identifier reference rewritten inside an enum or namespace.

The implementation never evaluates enum constants or infers bindings. The Go
oracle reports real checker values as IEEE-754 bits or strings and resolves
identifier containers across the source file, including declaration names that
become assignment targets after namespace export lowering. The C# verifier
reconstructs OracleRuntimeSyntaxResolver from that data. Transforming an enum
without a resolver throws InvalidOperationException.

Binder.IsParameterPropertyDeclaration is used only for explicit fail-fast
detection of the unimplemented constructor parameter-property path. The C#
verifier also runs Binder.BindSourceFile so binder-initialized node flags, such
as HasAsyncFunctions, match the bound Go oracle.

## Implemented behavior

- Emits the leading var declaration only for the first merged declaration of a
  name in the current scope; block scopes use let.
- Lowers enums and preserved const enums into immediately invoked closures with
  explicit numeric reverse mappings, string-value omission, checker-driven
  constant folding, and resolver-driven member references.
- Lowers instantiated namespaces/modules into nested immediately invoked
  closures, including explicit nesting and parser-generated exported modules for
  dotted paths. Non-instantiated declarations are erased by the preceding type
  eraser.
- Converts exported namespace variables with initializers into namespace
  assignments, inlines multiple assignments as comma expressions, and omits
  declarations without initializers.
- Keeps local functions/classes inside the namespace closure and appends
  namespace export assignments for exported functions/classes. Local exported
  identifiers are rewritten through checker container data.
- Converts internal import-equals aliases into local or exported assignments,
  and elides ES import/export declarations and external import-equals inside
  namespace bodies according to the upstream scope rules.
- Preserves comment/source-map ranges, NoLeadingComments/NoTrailingComments
  behavior, and System-module top-level comment rules.

## Explicit gaps and boundaries

- Exported binding-pattern variables inside namespaces require the upstream
  destructuring flattener and throw NotSupportedException.
- Constructor parameter-property rewriting throws NotSupportedException.
- Anonymous class declarations that require generated names throw
  NotSupportedException. Named classes without parameter properties are
  supported.
- Generated names for enum and module declarations are materialized from the
  declaration name. Upstream normally resolves these through Printer's name
  generator; C# EmitContext does not yet carry AutoGenerateInfo or the general
  name generator, so collision-driven renaming beyond this rule is not modeled.
- Class expressions and other constructs are traversed generically; specialized
  decorator, metadata, parameter-property, and legacy runtime rewrites remain out
  of scope.
- Const-enum reference inlining is a separate upstream transform
  (inliners.ConstEnumInliningTransformer). When a const enum is erased here,
  references such as Hidden.A remain for that later stage.
- Source-map generation, declaration emit, syntax diagnostics, and complete
  transpile.TranspileModule output are not verified.
- Three explicit negative checks confirm fail-fast behavior for exported
  namespace destructuring, constructor parameter properties, and a missing
  checker resolver.

Run the verifier through the repository runner:

    eng/verify/run.ps1 -Name tsruntime -Configuration Release
