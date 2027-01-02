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
- strict property initialization and simple constructor data-flow assignments,
  index-signature constraints, and duplicate index signatures.

Explicit boundaries, checked directly in C#, are decorators, JSDoc, class-level
generic constraints/defaults/variance, merged class declarations, mixin base type
variables, constructor overload/implementation matching, constructor
parameter properties, static-block property inference, computed property/member
declarations, constructor bodies with statements, conditional constructor
property flow, function/constructor type annotations, and non-property member
source checking. The verifier also checks that valid static readonly properties
receive distinct cached unique-symbol types with canonical declaration symbols
and upstream symbol-ID names, while invalid properties use the shared `symbol`
type.
The class entry points are ready for the later Checker/SourceChecking dispatch
to invoke; this verifier calls them directly.

Run from the repository root:

```powershell
dotnet build eng/verify/checkclass/CheckClassVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/checkclass/bin/Release/net11.0/CheckClassVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

The Go oracle uses `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`.
