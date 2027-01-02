# Check class differential verifier

`CheckClassVerifier.csproj` is the independent verification project for the
`Checker/ClassChecking` slice. It references the real `TypeScriptCS.Core`
project, uses the unique assembly name `CheckClassVerifier`, and relies on the
exact `InternalsVisibleTo("CheckClassVerifier")` attribute under
`src/TypeScriptCS.Core/Checker/ClassChecking/AssemblyInfo.cs`.

The verifier parses and binds TypeScript sources with the main project and runs
the same cases through a temporary Go overlay of the pinned read-only upstream
checker. It compares diagnostics, return values, class instance/static type
shape, inherited members, and construct-signature facts.

Covered behavior:

- class heritage grammar: clause ordering, duplicate clauses, multiple extends,
  trailing commas, empty type-argument lists, empty extends lists, and parse
  error suppression;
- class instance and static types, `this` type construction, generic class
  references, prototype typing, inherited members, explicit/default/derived
  construct signatures, parameter types, return types, and minimum arity;
- property declarations: annotations, literal initializers, optionality,
  duplicate properties, accessor/property collisions, static `prototype` and
  built-in Function-name conflicts, abstract initializers, and definite
  assignment grammar, including static readonly `unique symbol` properties,
  parenthesized forms, and invalid placement or operand diagnostics;
- inheritance declaration checks: non-constructor bases, recursive bases,
  generic base arity, instance/static assignability, implements checks,
  override modifier diagnostics, noImplicitOverride, and property/member kind
  override conflicts, including missing interface index signatures and
  single/multiple missing-property diagnostic chains;
- late-bound computed class member names and diagnostics for non-literal
  computed expressions, compared with the Go oracle;
- strict property initialization and simple constructor data-flow assignments,
  index-signature constraints, and duplicate index signatures.
- method declarations: signatures, parameters, returns, abstract methods,
  overloads, duplicate implementations, modifier agreement, computed-name
  grammar, and implicit-any diagnostics;
- constructor declarations: signatures, parameter properties (including
  generic classes), overloads, multiple implementations, derived super-call
  requirements, extends-null handling, initializer/optional grammar, and simple
  statement bodies;
- accessor declarations: grammar, getter/setter pairing, abstract and
  accessibility agreement, getter return paths, getter/setter type resolution,
  computed names, and simple statement bodies;
- class-member assignability through anonymous function/method types and
  class-aware overload signature compatibility used by method overrides and
  abstract method implementations.
- recursive callable relations through the shared assignability cache,
  including callable interface implementations and private nominal member
  identity diagnostics.

Explicit boundary cases checked directly in C# include decorators, JSDoc,
class-level generic constraints/defaults/variance, merged class declarations,
mixin base type variables, static-block property inference, wide computed
property index constraints, conditional constructor property flow,
function/constructor type annotations, binding-pattern parameters,
generator/async class members, and body statements other than block, empty,
expression, return, if, and variable statements. Constructor `this` property
assignments are checked as ordinary strict differential cases against the Go
oracle. Integrated `this`/`super` expression checking is also verified by
`eng/verify/checkthis`, and `new` expressions use the shared
`Checker/NewExpressions` slice.
The standalone checker setup keeps `AutoArrayType` as a unique marker distinct
from `any`, matching the fallback used by upstream global-type initialization.
The verifier also checks that valid static readonly properties receive distinct
cached unique-symbol types with canonical declaration symbols and upstream
symbol-ID names, while invalid properties use the shared `symbol` type.
`Checker/SourceChecking` dispatches class declarations and supported class
members through these entry points; this verifier also calls them directly.

Run from the repository root:

```powershell
dotnet build eng/verify/checkclass/CheckClassVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/checkclass/bin/Release/net11.0/CheckClassVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The Go oracle uses `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`.
